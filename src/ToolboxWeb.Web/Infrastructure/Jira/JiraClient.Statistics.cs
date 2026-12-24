using System.Globalization;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// The sync of Statistics (Services/JiraStatisticsService.cs): first a light list of keys, then the
// issues that changed, in full. GET and searches only.
public sealed partial class JiraClient
{
    private const int StatRefPage = 1000;

    public async Task<List<JiraStatRef>> GetStatRefsAsync(string jql, bool withSubtaskCount, CancellationToken cancellationToken = default)
    {
        var refs = new List<JiraStatRef>();
        while (refs.Count < MaxIssues)
        {
            // By key, so an issue that changes meanwhile does not move to another page.
            using var doc = JsonDocument.Parse(await PostSearchAsync(
                jql + " ORDER BY key ASC", refs.Count, StatRefPage, withSubtaskCount ? "updated,subtasks" : "updated", strict: false, cancellationToken));
            var page = Items(doc.RootElement, "issues").Select(item =>
            {
                var fields = item.TryGetProperty("fields", out var f) ? f : default;
                return new JiraStatRef(ReadString(item, "key") ?? string.Empty, ReadString(fields, "updated") ?? string.Empty, Items(fields, "subtasks").Count());
            }).ToList();
            refs.AddRange(page);
            if (page.Count == 0 || !doc.RootElement.TryGetProperty("total", out var total) || !total.TryGetInt32(out var count) || refs.Count >= count)
            {
                break;
            }
        }

        return refs;
    }

    // expand=changelog is what takes the time: about two seconds for 100 issues. The search holds the
    // first 20 logs of an issue; an issue with more is asked for all of them.
    public async Task<List<JiraStatIssue>> GetStatIssuesAsync(
        IReadOnlyList<string> issueKeys, string me, IReadOnlySet<string> doneStatusIds, CancellationToken cancellationToken = default)
    {
        var typeField = await ResolveSubTaskTypeFieldAsync(cancellationToken);
        var fieldList = "summary,project,issuetype,status,assignee,created,updated,duedate,timetracking,worklog" + (typeField is null ? string.Empty : "," + typeField);
        using var doc = JsonDocument.Parse(await GetStringAsync(
            "/rest/api/2/search?expand=changelog&validateQuery=false&maxResults=" + issueKeys.Count.ToString(CultureInfo.InvariantCulture)
                + "&fields=" + Uri.EscapeDataString(fieldList)
                + "&jql=" + Uri.EscapeDataString("key in (" + string.Join(", ", issueKeys) + ")"),
            cancellationToken));

        var issues = new List<JiraStatIssue>();
        foreach (var item in Items(doc.RootElement, "issues"))
        {
            var fields = item.GetProperty("fields");
            var issue = MapStatIssue(item, fields, typeField, me, doneStatusIds);
            var worklog = fields.TryGetProperty("worklog", out var w) ? w : default;
            var inline = Items(worklog, "worklogs").Count();
            issue.Logs = OwnLogs(worklog, me);
            if ((ReadLong(worklog, "total") ?? 0) > inline)
            {
                using var all = JsonDocument.Parse(await GetStringAsync("/rest/api/2/issue/" + Uri.EscapeDataString(issue.Key) + "/worklog", cancellationToken));
                issue.Logs = OwnLogs(all.RootElement, me);
            }

            issues.Add(issue);
        }

        return issues;
    }

    private static JiraStatIssue MapStatIssue(JsonElement item, JsonElement fields, string? typeField, string me, IReadOnlySet<string> doneStatusIds)
    {
        JsonElement Obj(string key) => fields.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;
        var project = Obj("project");
        var type = Obj("issuetype");
        var status = Obj("status");
        return new JiraStatIssue
        {
            Key = ReadString(item, "key") ?? string.Empty,
            Summary = ReadString(fields, "summary") ?? string.Empty,
            Project = ReadString(project, "key") ?? string.Empty,
            Category = project.ValueKind == JsonValueKind.Object ? ReadNestedName(project, "projectCategory").Trim() : string.Empty,
            Type = (ReadString(type, "name") ?? string.Empty).Trim(),
            Subtask = type.ValueKind == JsonValueKind.Object && type.TryGetProperty("subtask", out var sub) && sub.ValueKind == JsonValueKind.True,
            SubTaskType = typeField is null ? string.Empty : ReadOptionValue(fields, typeField),
            Status = (ReadString(status, "name") ?? string.Empty).Trim(),
            StatusCategory = status.ValueKind == JsonValueKind.Object && status.TryGetProperty("statusCategory", out var category)
                ? ReadString(category, "key") ?? string.Empty
                : string.Empty,
            Mine = string.Equals(ReadString(Obj("assignee"), "name"), me, StringComparison.OrdinalIgnoreCase),
            Created = ParseJiraDate(ReadString(fields, "created")) ?? DateTime.MinValue,
            Updated = ReadString(fields, "updated") ?? string.Empty,
            Due = ParseDateOnly(ReadString(fields, "duedate")),
            EstimateSeconds = ReadLong(Obj("timetracking"), "originalEstimateSeconds") ?? 0,
            SpentSeconds = ReadLong(Obj("timetracking"), "timeSpentSeconds") ?? 0,
            Moves = ReadStatusMoves(item)
                .Select(x => new JiraStatMove(x.At, x.From.Trim(), x.To.Trim(), doneStatusIds.Contains(x.FromId), doneStatusIds.Contains(x.ToId)))
                .ToList()
        };
    }

    private static List<JiraStatLog> OwnLogs(JsonElement worklog, string me) => Items(worklog, "worklogs")
        .Where(x => x.TryGetProperty("author", out var author) && string.Equals(ReadString(author, "name"), me, StringComparison.OrdinalIgnoreCase))
        .Select(x => (Started: ParseJiraDate(ReadString(x, "started")), Created: ParseJiraDate(ReadString(x, "created")), Seconds: ReadLong(x, "timeSpentSeconds") ?? 0))
        .Where(x => x.Started is not null && x.Seconds > 0)
        .Select(x => new JiraStatLog(x.Started!.Value, x.Created ?? x.Started.Value, x.Seconds))
        .ToList();
}
