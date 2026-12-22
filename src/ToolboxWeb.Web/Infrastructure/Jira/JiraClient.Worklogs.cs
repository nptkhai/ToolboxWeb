using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Logging time (Services/JiraWorklogService.cs). The company's Jira has the WorklogPRO add-on: only
// its own API can fill its "Over Time?" box, so logs go through it when it is there
// (docs/JIRA_API.md, sections 4 and 5).
public sealed partial class JiraClient
{
    private const string WorklogPro = "/rest/com.deniz.jira.worklog/1.0";

    public async Task<JiraIssueTime> GetIssueTimeAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var path = "/rest/api/2/issue/" + Uri.EscapeDataString(issueKey);
        var issueTask = GetStringAsync(path + "?fields=timetracking", cancellationToken);
        var logsTask = GetStringAsync(path + "/worklog", cancellationToken);
        await Task.WhenAll(issueTask, logsTask);
        var me = await GetMyNameAsync(cancellationToken);
        using var issue = JsonDocument.Parse(issueTask.Result);
        using var logs = JsonDocument.Parse(logsTask.Result);
        var tracking = issue.RootElement.GetProperty("fields").TryGetProperty("timetracking", out var value) ? value : default;
        return new JiraIssueTime
        {
            Key = ReadString(issue.RootElement, "key") ?? issueKey,
            EstimateSeconds = ReadLong(tracking, "originalEstimateSeconds") ?? 0,
            SpentSeconds = ReadLong(tracking, "timeSpentSeconds") ?? 0,
            RemainingSeconds = ReadLong(tracking, "remainingEstimateSeconds") ?? 0,
            Mine = logs.RootElement.GetProperty("worklogs").EnumerateArray()
                .Where(x => x.TryGetProperty("author", out var author) && string.Equals(ReadString(author, "name"), me, StringComparison.OrdinalIgnoreCase))
                .Select(x => new JiraOwnLog(
                    ReadString(x, "id") ?? string.Empty,
                    ParseJiraDate(ReadString(x, "started")) ?? DateTime.MinValue,
                    ReadLong(x, "timeSpentSeconds") ?? 0))
                .ToList()
        };
    }

    public async Task<List<JiraLogAttribute>?> GetLogAttributesAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        using var doc = await GetWorklogProAsync("/attr/applicable/" + Uri.EscapeDataString(issueKey), cancellationToken);
        return doc?.RootElement.EnumerateArray()
            .Where(x => !x.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.False)
            .Select(x => new JiraLogAttribute(
                (int)(ReadLong(x, "id") ?? 0),
                (ReadString(x, "name") ?? string.Empty).Trim(),
                ReadString(x, "type") ?? string.Empty,
                x.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.True,
                ReadString(x, "defaultValue") ?? string.Empty))
            .ToList();
    }

    public async Task<Dictionary<string, int>> GetLogDaysBackAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        var limits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using var doc = await GetWorklogProAsync("/periods/limits", cancellationToken);
        // Sent as text; -1 is "no limit".
        if (doc is null || !int.TryParse(ReadString(doc.RootElement, "daysLimitPast"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) || days < 0)
        {
            return limits;
        }

        using var exempt = await GetWorklogProAsync("/periods/exempt", cancellationToken);
        var roles = exempt is not null && exempt.RootElement.TryGetProperty("dateRangeExemption", out var on) && on.ValueKind == JsonValueKind.True
            ? RoleIds(exempt.RootElement, "exemptRoles")
            : [];

        // Roles are given per project: one issue answers for all of its project.
        foreach (var project in issueKeys.GroupBy(x => x[..x.LastIndexOf('-')], StringComparer.OrdinalIgnoreCase))
        {
            if (roles.Count > 0)
            {
                using var mine = await GetWorklogProAsync("/issues/worklog/permission?issueKey=" + Uri.EscapeDataString(project.First()), cancellationToken);
                if (mine is not null && RoleIds(mine.RootElement, "projectRoles").Overlaps(roles))
                {
                    continue;
                }
            }

            foreach (var key in project)
            {
                limits[key] = days;
            }
        }

        return limits;
    }

    private static HashSet<long> RoleIds(JsonElement element, string name) =>
        element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(x => ReadLong(x, "roleId") ?? 0).Where(x => x > 0).ToHashSet()
            : [];

    public async Task<Dictionary<int, string>> GetLogAttributeValuesAsync(string worklogId, CancellationToken cancellationToken = default)
    {
        using var doc = await GetWorklogProAsync("/worklog/" + Uri.EscapeDataString(worklogId), cancellationToken);
        var values = new Dictionary<int, string>();
        if (doc is not null && doc.RootElement.TryGetProperty("workLogAttributes", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                values[(int)(ReadLong(item, "attrTypeId") ?? 0)] = ReadString(item, "attrValue") ?? string.Empty;
            }
        }

        return values;
    }

    public async Task AddWorklogAsync(JiraNewLog log, CancellationToken cancellationToken = default)
    {
        var offset = AppClock.TimeZone.GetUtcOffset(log.Started);
        var zone = (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hhmm", CultureInfo.InvariantCulture);
        var started = log.Started.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var adjust = log.Remaining switch { JiraLogRemaining.Zero => "new", JiraLogRemaining.Leave => "leave", _ => "auto" };
        string path;
        Dictionary<string, object> body;
        if (log.Attributes is { } attributes)
        {
            path = WorklogPro + "/worklog";
            body = new Dictionary<string, object>
            {
                ["issueKey"] = log.IssueKey,
                ["workStart"] = started + zone,
                ["timeSpent"] = log.Seconds,
                ["comment"] = log.Comment,
                ["adjustEstimate"] = adjust,
                ["workLogAttributes"] = attributes.Select(x => new Dictionary<string, object> { ["attrTypeId"] = x.Key, ["attrValue"] = x.Value }).ToList()
            };
            if (adjust == "new")
            {
                body["newEstimate"] = "0h";
            }
        }
        else
        {
            path = "/rest/api/2/issue/" + Uri.EscapeDataString(log.IssueKey) + "/worklog?adjustEstimate=" + adjust + (adjust == "new" ? "&newEstimate=0h" : string.Empty);
            body = new Dictionary<string, object>
            {
                ["started"] = started + ".000" + zone,
                ["timeSpentSeconds"] = log.Seconds,
                ["comment"] = log.Comment
            };
        }

        var json = JsonSerializer.Serialize(body);
        await ReadSuccessAsync(await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url(path))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }, cancellationToken));
    }

    public async Task DeleteWorklogAsync(string issueKey, string worklogId, string remaining, CancellationToken cancellationToken = default)
    {
        var path = "/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "/worklog/" + Uri.EscapeDataString(worklogId)
            + (remaining is JiraLogRemaining.Auto or JiraLogRemaining.Leave ? "?adjustEstimate=" + remaining : "?adjustEstimate=new&newEstimate=" + Uri.EscapeDataString(remaining));
        await ReadSuccessAsync(await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Delete, Url(path));
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }, cancellationToken));
    }

    // Null when this Jira does not have the add-on: a 404, or (behind a sign-in filter) a page
    // instead of JSON. Any other failure is a failure: guessing "no add-on" would drop the overtime box.
    private async Task<JsonDocument?> GetWorklogProAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, Url(WorklogPro + path));
            request.Headers.Accept.ParseAdd("application/json");
            return request;
        }, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var body = await ReadSuccessAsync(response);
        return response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true ? JsonDocument.Parse(body) : null;
    }
}
