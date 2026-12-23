using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Logging time through the form behind WorklogPRO's own "Log Work" dialog. The add-on's REST write
// (POST …/1.0/worklog) refused this company's accounts with an empty 403 while the same log went
// through in the dialog (2026-12-23), so the app sends what the dialog sends (docs/JIRA_API.md, section 5).
public sealed partial class JiraClient
{
    private const string LogFormAction = "/secure/WPCreateWorklogOnIssueWithWorkLogAction";
    private const string DefaultLogDateFormat = "dd/MMM/yy h:mm a";

    private async Task AddWorklogProAsync(JiraNewLog log, IReadOnlyDictionary<int, string> attributes, string adjust, CancellationToken cancellationToken)
    {
        // The form is read first: it carries the token Jira wants back, and tells which boxes this issue has.
        var page = await ReadSuccessAsync(await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, Url(LogFormAction + "!default.jspa?inline=true&decorator=dialog&issueKey=" + Uri.EscapeDataString(log.IssueKey))),
            cancellationToken));
        var action = LogFormTag().Match(page) is { Success: true } form ? AttributeOf(form.Value, "action") : null;
        var token = action is null ? null : TokenInAction().Match(action) is { Success: true } found ? found.Groups[1].Value : null;
        if (token is null)
        {
            // A page without the form: Jira does not offer it here. Nothing was sent.
            throw Refused(HttpStatusCode.Forbidden, ErrorsIn(page));
        }

        var inputs = InputTag().Matches(page).Select(x => x.Value).ToList();
        string? ValueOf(string attribute, string value) =>
            inputs.FirstOrDefault(x => AttributeOf(x, attribute) == value) is { } input ? AttributeOf(input, "value") : null;

        // Java writes AM/PM as "a", .NET as "tt"; the other letters are the same.
        var format = (ValueOf("id", "worklogpro-java-date-time-format") is { Length: > 0 } given ? given : DefaultLogDateFormat).Replace("a", "tt", StringComparison.Ordinal);
        var shown = log.Started.ToString(format, CultureInfo.InvariantCulture);
        var fields = new List<KeyValuePair<string, string>>();
        void Add(string name, string value) => fields.Add(new(name, value));

        Add("inline", "true");
        Add("decorator", "dialog");
        Add("jql", string.Empty);
        Add("navFilter", string.Empty);
        Add("issueKey", log.IssueKey);
        Add("filterByProjectKey", log.IssueKey[..log.IssueKey.LastIndexOf('-')]);
        Add("worklogAuthorUsername", await GetMyNameAsync(cancellationToken));
        Add("period", "none");
        Add("timeLogged", TimeText(log.Seconds));
        Add("startDateJS", shown);
        Add("startDate", log.Started.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Add("endDateJS", shown.Split(' ')[0]);
        Add("endDate", log.Started.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("adjustEstimate", adjust);
        if (adjust == "new")
        {
            Add("newEstimate", "0h");
        }

        Add("remainingEstimateOptionsExpanded", "false");
        foreach (var (id, value) in attributes)
        {
            var name = "wa_" + id.ToString(CultureInfo.InvariantCulture);
            var box = inputs.FirstOrDefault(x => AttributeOf(x, "name") == name && AttributeOf(x, "type") == "checkbox");
            if (box is null)
            {
                Add(name, value);
            }
            else if (value.Trim().ToLowerInvariant() is "yes" or "true" or "on" or "1")
            {
                // As a browser does: a box that is not ticked is not sent at all.
                Add(name, AttributeOf(box, "value") is { Length: > 0 } ticked ? ticked : "on");
            }
        }

        Add("comment", log.Comment);
        Add("commentLevel", string.Empty);

        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Url(LogFormAction + ".jspa?atl_token=" + Uri.EscapeDataString(token)))
        {
            Content = new FormUrlEncodedContent(fields)
        }, cancellationToken);
        var answer = await ReadSuccessAsync(response);
        // Jira answers 200 to a form it did not take too; these headers come only with a log that was written.
        if (response.Headers.Contains("X-Worklogpro_workloglist")
            || (response.Headers.TryGetValues("X-Atlassian-Dialog-Control", out var control) && control.Any(x => x.StartsWith("DONE", StringComparison.OrdinalIgnoreCase))))
        {
            return;
        }

        if (ErrorsIn(answer) is { Count: > 0 } errors)
        {
            throw Refused(HttpStatusCode.BadRequest, errors);
        }

        // Neither a yes nor a reason: the caller looks in Jira for the log.
        throw new InvalidOperationException("Jira did not say what became of the log.");
    }

    // "1h 30m": hours and minutes only, since how long a day is belongs to Jira's settings.
    private static string TimeText(long seconds)
    {
        var (hours, minutes) = (seconds / 3600, seconds % 3600 / 60);
        return minutes == 0 ? hours + "h" : hours == 0 ? minutes + "m" : hours + "h " + minutes + "m";
    }

    private static JiraApiException Refused(HttpStatusCode status, IReadOnlyList<string> messages) =>
        new(status, JsonSerializer.Serialize(new { errorMessages = messages }));

    private static List<string> ErrorsIn(string html) =>
        ErrorElement().Matches(html)
            .Select(x => WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(x.Groups[2].Value, "<[^>]+>", " "), @"\s+", " ")).Trim())
            .Where(x => x.Length is > 0 and <= 300)
            .Distinct()
            .Take(5)
            .ToList();

    private static string? AttributeOf(string tag, string name) =>
        Regex.Match(tag, @"\s" + name + @"\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase) is { Success: true } match ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;

    [GeneratedRegex(@"<form\b[^>]*\baction=""[^""]*WPCreateWorklogOnIssueWithWorkLogAction\.jspa[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LogFormTag();

    [GeneratedRegex(@"[?&]atl_token=([^&#]+)")]
    private static partial Regex TokenInAction();

    [GeneratedRegex(@"<input\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InputTag();

    [GeneratedRegex(@"<(div|span|p|li)\b[^>]*\bclass=""[^""]*(?<![\w-])(?:error|errorMessage|aui-message-error)(?![\w-])[^""]*""[^>]*>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ErrorElement();
}
