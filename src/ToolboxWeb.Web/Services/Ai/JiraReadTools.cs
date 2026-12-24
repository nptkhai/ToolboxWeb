using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>
/// The tools of <see cref="McpTools"/>: what a model may have read from Jira, for the MCP server
/// (Services/Ai/Mcp/McpJiraTools.cs) and the Jira assistant (AiAssistantService).
/// </summary>
public interface IJiraReadTools
{
    /// <summary>What Jira has, or why it could not be read, in words the model can pass on.</summary>
    /// <param name="name">A name of <see cref="McpTools.All"/>.</param>
    Task<McpToolResult> RunAsync(JiraSession session, string name, JsonObject arguments, CancellationToken cancellationToken);
}

/// <summary>
/// Reads only: nothing here may call a service or client method that writes. An AI app gets the
/// answer without the person seeing it first, so all of it passes <see cref="Finish"/> (masking),
/// blocked projects are left out, and people are named by their part.
/// </summary>
public sealed class JiraReadTools(
    IJiraWorkService work,
    IJiraRequestService requests,
    IJiraCatalogService catalogs,
    IJiraWorklogService worklogs,
    IAiConnectionService connections,
    IStringLocalizer<SharedResource> localizer,
    ILogger<JiraReadTools> logger) : IJiraReadTools
{
    private const int MaxJql = 4000;
    private const int MaxNames = 500;

    /// <summary>The longest list answer, in characters: more is left out and said ("more": true).</summary>
    internal const int MaxListAnswer = 20000;

    private const int MaxDescription = 12000;
    private const int MaxComments = 20;
    private const int MaxCommentText = 16000;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);

    // A model may use many tools at once; Jira is shared with the whole company.
    private static readonly SemaphoreSlim AtOnce = new(3, 3);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<McpToolResult> RunAsync(JiraSession session, string name, JsonObject arguments, CancellationToken cancellationToken)
    {
        var rules = await connections.GetRulesAsync(cancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            await AtOnce.WaitAsync(limit.Token);
            try
            {
                return await ReadAsync(session, name, arguments, rules, limit.Token);
            }
            finally
            {
                AtOnce.Release();
            }
        }
        catch (AiUserException ex)
        {
            return new McpToolResult(ex.Message, IsError: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new McpToolResult(localizer["Ai.Mcp.Timeout"].Value, IsError: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The type only: Jira's words can repeat what was asked.
            logger.LogWarning("Reading Jira for AI ({Tool}) failed: {Error}", name, ex.GetType().Name);
            var message = JiraErrorHelper.ToUserMessage(ex, localizer["Ai.Mcp.JiraFailed"].Value, localizer["Ai.Mcp.JiraRefused"].Value, localizer["Jira.NotFound"].Value, localizer["Ai.Mcp.BadQuery"].Value, withJiraMessages: true);
            return new McpToolResult(AiRedactor.Redact(message).Text, IsError: true);
        }
    }

    private async Task<McpToolResult> ReadAsync(JiraSession session, string name, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        object answer = name switch
        {
            McpTools.Search => await SearchAsync(session, arguments, rules, cancellationToken),
            McpTools.Issue => await IssueAsync(session, arguments, rules, cancellationToken),
            McpTools.MyWork => await MyWorkAsync(session, arguments, rules, cancellationToken),
            McpTools.NextSteps => await NextStepsAsync(session, arguments, rules, cancellationToken),
            McpTools.LoggedTime => await LoggedTimeAsync(session, arguments, rules, cancellationToken),
            McpTools.Catalog => await CatalogAsync(session, arguments, rules, cancellationToken),
            _ => throw Fail("Ai.InvalidRequest")
        };
        return new McpToolResult(name == McpTools.Issue ? Finish(answer) : FinishList(answer));
    }

    private async Task<object> SearchAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var jql = Text(arguments, "jql");
        if (jql is null || jql.Length > MaxJql)
        {
            throw Fail("Ai.Mcp.NeedJql", MaxJql);
        }

        var found = await work.SearchFirstAsync(session, jql, Number(arguments, "limit", McpTools.DefaultIssues, McpTools.MaxIssues), null, strict: true, cancellationToken);
        var me = await session.Client.GetMyNameAsync(cancellationToken);
        var shown = found.Issues.Where(x => IsAllowed(x, rules)).Select(x => Row(x, me)).ToList();
        return new
        {
            today = Day(AppClock.Today),
            // With blocked projects the total would tell how many of their issues match.
            total = rules.BlockedProjects.Count == 0 ? found.Total : (int?)null,
            more = found.Truncated || found.Total > found.Issues.Count,
            issues = shown,
            notes = Notes(rules, found.Warnings)
        };
    }

    private async Task<object> IssueAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var issue = await FindAsync(session, arguments, rules, cancellationToken);
        var detail = await work.GetIssueAsync(session, issue.Key, cancellationToken);
        var me = await session.Client.GetMyNameAsync(cancellationToken);
        var text = new AiIssueText(localizer);
        text.Body(detail, issue, MaxDescription, MaxComments, MaxCommentText, until: null);
        return new { today = Day(AppClock.Today), issue = Row(issue, me), text = text.ToString(), notes = text.Notes.Count > 0 ? text.Notes : null };
    }

    private async Task<object> MyWorkAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var data = await requests.GetAsync(session, Number(arguments, "finished_days", McpTools.DefaultFinishedDays, McpTools.MaxFinishedDays), finished: false, cancellationToken);
        var me = await session.Client.GetMyNameAsync(cancellationToken);
        var unclaimed = data.Unclaimed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var subtasks = data.Subtasks.Where(x => IsAllowed(x, rules)).ToLookup(x => x.StatusCategory == "done");
        var waiting = data.Parents.Where(x => unclaimed.Contains(x.Key) && IsAllowed(x, rules)).ToList();
        return new
        {
            today = data.Today,
            openSubtasks = List(Urgent(subtasks[false])),
            finishedSubtasks = List(subtasks[true].OrderByDescending(x => x.Updated)),
            withoutSubtask = List(Urgent(waiting)),
            notes = Notes(rules, data.Warnings)
        };

        object List(IEnumerable<JiraWorkIssue> issues)
        {
            var all = issues.ToList();
            return new { count = all.Count, more = all.Count > McpTools.MaxIssues ? true : (bool?)null, issues = all.Take(McpTools.MaxIssues).Select(x => Row(x, me)).ToList() };
        }

        static IEnumerable<JiraWorkIssue> Urgent(IEnumerable<JiraWorkIssue> issues) => issues.OrderByDescending(x => x.DaysLate).ThenBy(x => x.DueDate ?? "9999");
    }

    private async Task<object> NextStepsAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var issue = await FindAsync(session, arguments, rules, cancellationToken);
        var steps = await session.Client.GetTransitionsAsync(issue.Key, cancellationToken);
        return new
        {
            key = issue.Key,
            status = issue.Status,
            steps = steps.Select(x => new { step = x.Name, to = x.ToStatus, needsResolution = x.NeedsResolution ? true : (bool?)null, needsFields = x.OtherRequired.Count > 0 ? x.OtherRequired : null }).ToList()
        };
    }

    private async Task<object> LoggedTimeAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var day = AppClock.Today;
        if (Text(arguments, "date") is { } date && !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            throw Fail("Ai.Mcp.NeedDate");
        }

        var logged = await worklogs.GetDayAsync(session, day, cancellationToken);
        var logs = logged.Logs.Where(x => IsAllowed(x.Key, rules)).ToList();
        return new
        {
            date = logged.Date,
            workingDay = logged.WorkingDay,
            totalHours = Hours(logs.Sum(x => x.Seconds)),
            logs = logs.Select(x => new { key = x.Key, start = TimeSpan.FromMinutes(x.Start).ToString(@"hh\:mm", CultureInfo.InvariantCulture), hours = Hours(x.Seconds) }).ToList(),
            notes = Notes(rules, [])
        };
    }

    private async Task<object> CatalogAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var kind = Text(arguments, "kind");
        if (kind is null || !McpTools.CatalogKinds.Contains(kind))
        {
            throw Fail("Ai.Mcp.NeedKind", string.Join(", ", McpTools.CatalogKinds));
        }

        var state = await catalogs.GetStateAsync(session.BaseUrl, cancellationToken);
        if (!state.Catalogs.TryGetValue(kind, out var catalog) || catalog.Data is not JsonArray items)
        {
            throw Fail("Ai.Mcp.NoCatalog");
        }

        // Only these: a project also carries its lead's name.
        string[] fields = kind == JiraCatalogKinds.Projects ? ["key", "name", "category"] : ["name", "category", "subtask"];
        var contains = Text(arguments, "contains");
        var all = items.OfType<JsonObject>()
            .Where(x => kind != JiraCatalogKinds.Projects || !rules.BlockedProjects.Contains(((string?)x["key"] ?? string.Empty).ToUpperInvariant()))
            .Where(x => contains is null || new[] { "key", "name" }.Any(f => ((string?)x[f])?.Contains(contains, StringComparison.OrdinalIgnoreCase) == true))
            .Select(x => new JsonObject(fields.Where(f => x[f] is not null).Select(f => KeyValuePair.Create(f, x[f]?.DeepClone()))))
            .ToList();
        return new { kind, count = all.Count, more = all.Count > MaxNames ? true : (bool?)null, items = all.Take(MaxNames).ToList(), syncedAt = Day(catalog.SyncedAt) };
    }

    private async Task<JiraWorkIssue> FindAsync(JiraSession session, JsonObject arguments, AiRules rules, CancellationToken cancellationToken)
    {
        var key = Text(arguments, "key");
        if (!JiraWorkService.IsValidKey(key))
        {
            throw Fail("Ai.Mcp.NeedKey");
        }

        // Before Jira is asked, and again on what it answers: an issue that was moved keeps its old key as a way in.
        Check(key!);
        var issue = await work.GetRowAsync(session, key!, cancellationToken) ?? throw Fail("Jira.NotFound");
        Check(issue.Key);
        return issue;

        void Check(string value)
        {
            if (!IsAllowed(value, rules))
            {
                throw Fail("Ai.ProjectBlocked", AiTaskService.ProjectOf(value));
            }
        }
    }

    private static bool IsAllowed(string key, AiRules rules) => !rules.BlockedProjects.Contains(AiTaskService.ProjectOf(key));

    private static bool IsAllowed(JiraWorkIssue issue, AiRules rules) => IsAllowed(issue.Key, rules) && (issue.Parent.Length == 0 || IsAllowed(issue.Parent, rules));

    /// <param name="me">The login name of the owner's own Jira account.</param>
    private static object Row(JiraWorkIssue x, string me) => new
    {
        key = x.Key,
        title = x.Summary,
        type = x.IssueType,
        status = x.Status,
        state = x.StatusTone,
        waiting = x.IsWaiting ? true : (bool?)null,
        priority = x.Priority.Length > 0 ? x.Priority : null,
        assignee = x.AssigneeName.Length == 0 && x.Assignee.Length == 0 ? "nobody" : string.Equals(x.AssigneeName, me, StringComparison.OrdinalIgnoreCase) ? "me" : "someone else",
        due = x.DueDate,
        daysLate = x.DaysLate > 0 ? x.DaysLate : (int?)null,
        estimateHours = x.EstimateHours,
        loggedHours = x.LoggedHours > 0 ? x.LoggedHours : (decimal?)null,
        updated = x.Updated?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        parent = x.Parent.Length > 0 ? x.Parent : null,
        parentTitle = x.ParentSummary.Length > 0 ? x.ParentSummary : null
    };

    private List<string>? Notes(AiRules rules, IEnumerable<string> warnings)
    {
        var notes = warnings.ToList();
        if (rules.BlockedProjects.Count > 0)
        {
            notes.Add(localizer["Ai.Mcp.Note.Blocked"].Value);
        }

        return notes.Count > 0 ? notes : null;
    }

    /// <summary>The answer as JSON, every text in it masked.</summary>
    internal static string Finish(object answer) => (Mask(JsonSerializer.SerializeToNode(answer, Json)) ?? new JsonObject()).ToJsonString(Json);

    /// <summary>The same for lists: when they are too long together, the longest one loses its last items and says so, so that no list goes missing.</summary>
    internal static string FinishList(object answer, int most = MaxListAnswer)
    {
        var root = JsonNode.Parse(Finish(answer))!.AsObject();
        var lists = new[] { root }.Concat(root.Select(x => x.Value).OfType<JsonObject>())
            .SelectMany(x => x.Select(p => p.Value).OfType<JsonArray>().Where(a => a.Count > 0 && a[0] is JsonObject).Select(a => (Owner: x, Items: a, Sizes: a.Select(i => i!.ToJsonString(Json).Length + 1).ToList())))
            .ToList();
        var length = root.ToJsonString(Json).Length;
        while (length > most && lists.Where(x => x.Items.Count > 1).MaxBy(x => x.Sizes.Sum()) is { Owner: not null } longest)
        {
            length -= longest.Sizes[^1];
            longest.Sizes.RemoveAt(longest.Sizes.Count - 1);
            longest.Items.RemoveAt(longest.Items.Count - 1);
            if ((bool?)longest.Owner["more"] != true)
            {
                longest.Owner["more"] = true;
                length += 12;
            }
        }

        return root.ToJsonString(Json);
    }

    private static JsonNode? Mask(JsonNode? node) => node switch
    {
        JsonObject x => new JsonObject(x.Select(p => KeyValuePair.Create(p.Key, Mask(p.Value)))),
        JsonArray x => new JsonArray([.. x.Select(Mask)]),
        JsonValue x when x.TryGetValue<string>(out var text) => JsonValue.Create(AiRedactor.Redact(text).Text),
        _ => node?.DeepClone()
    };

    private static string? Text(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private static int Number(JsonObject arguments, string name, int usual, int most) =>
        arguments[name] is JsonValue value && value.TryGetValue<double>(out var number) ? (int)Math.Clamp(number, 1, most) : usual;

    private static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Hours(long seconds) => Math.Round(seconds / 3600m, 2);

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}
