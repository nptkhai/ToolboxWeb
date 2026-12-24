using System.Globalization;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Reads for the Requests screen (/requests.html): the person's subtasks with their parents, the
/// parents nobody picked up yet, and the history that tells a reopened parent. Writes nothing.
/// </summary>
public interface IJiraRequestService
{
    /// <param name="finished">Also my finished parents without a subtask of mine (<see cref="JiraRequestData.Finished"/>).</param>
    Task<JiraRequestData> GetAsync(JiraSession session, int days, bool finished = false, CancellationToken cancellationToken = default);

    /// <summary>Status changes per issue, oldest first; an issue Jira does not show is left out.</summary>
    Task<Dictionary<string, List<JiraStatusMove>>> GetHistoryAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);

    Task<JiraRequestSiblings> GetSiblingsAsync(JiraSession session, string parentKey, CancellationToken cancellationToken = default);

    Task<JiraIssueTimeline> GetTimelineAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    /// <summary>How many comments and files the issues have, and when somebody else last wrote.</summary>
    Task<List<JiraIssueMark>> GetMarksAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);
}

public sealed class JiraRequestService : IJiraRequestService
{
    /// <summary>How far back finished subtasks can be listed; the first is the default.</summary>
    public static readonly int[] DayChoices = [30, 60, 90];

    /// <summary>The most issues one history request, and one "key in (…)" query, holds.</summary>
    public const int MaxKeys = 100;

    private static readonly string[] SubtaskFields = ["created"];
    private static readonly string[] ParentFields = ["created", "subtasks"];

    private readonly IJiraWorkService _work;

    public JiraRequestService(IJiraWorkService work)
    {
        _work = work;
    }

    public async Task<JiraRequestData> GetAsync(JiraSession session, int days, bool finished = false, CancellationToken cancellationToken = default)
    {
        var subtasksTask = _work.SearchAsync(
            session,
            string.Create(CultureInfo.InvariantCulture, $"issuetype in subTaskIssueTypes() AND assignee = currentUser() AND (statusCategory != Done OR updated >= -{days}d) ORDER BY updated DESC"),
            SubtaskFields,
            cancellationToken);
        var openTask = _work.SearchAsync(
            session,
            "issuetype in standardIssueTypes() AND assignee = currentUser() AND statusCategory != Done ORDER BY updated DESC",
            ParentFields,
            cancellationToken);
        var finishedTask = finished
            ? _work.SearchAsync(
                session,
                string.Create(CultureInfo.InvariantCulture, $"issuetype in standardIssueTypes() AND assignee = currentUser() AND statusCategory = Done AND updated >= -{days}d ORDER BY updated DESC"),
                ParentFields,
                cancellationToken)
            : Task.FromResult(new JiraWorkSearchResult());
        await Task.WhenAll(subtasksTask, openTask, finishedTask);
        var subtasks = subtasksTask.Result;
        var open = openTask.Result;
        var closed = finishedTask.Result;

        var withMine = subtasks.Issues.Select(x => x.Parent).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var readKeys = open.Issues.Concat(closed.Issues).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Parents that are finished, or somebody else's.
        var missingTask = SearchChunksAsync(session, "key in ({0})", withMine.Where(x => !readKeys.Contains(x)), ParentFields, cancellationToken);

        // A parent with subtasks but none of mine above: mine may only be older than the chosen days.
        var unsure = open.Issues.Concat(closed.Issues).Where(x => x.SubtaskCount > 0 && !withMine.Contains(x.Key)).Select(x => x.Key).ToList();
        var olderTask = SearchChunksAsync(session, "parent in ({0}) AND assignee = currentUser()", unsure, null, cancellationToken);
        await Task.WhenAll(missingTask, olderTask);

        withMine.UnionWith(olderTask.Result.SelectMany(x => x.Issues).Select(x => x.Parent));
        var results = missingTask.Result.Concat(olderTask.Result).Append(subtasks).Append(open).Append(closed).ToList();
        return new JiraRequestData
        {
            Today = AppClock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Subtasks = subtasks.Issues,
            Parents = open.Issues.Concat(closed.Issues).Concat(missingTask.Result.SelectMany(x => x.Issues)).ToList(),
            Unclaimed = open.Issues.Select(x => x.Key).Where(x => !withMine.Contains(x)).ToList(),
            Finished = closed.Issues.Select(x => x.Key).Where(x => !withMine.Contains(x)).ToList(),
            Truncated = results.Any(x => x.Truncated),
            Warnings = results.SelectMany(x => x.Warnings).Distinct().ToList()
        };
    }

    public Task<Dictionary<string, List<JiraStatusMove>>> GetHistoryAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default) =>
        session.Client.GetStatusHistoryAsync(keys, cancellationToken);

    public async Task<JiraRequestSiblings> GetSiblingsAsync(JiraSession session, string parentKey, CancellationToken cancellationToken = default)
    {
        var mineTask = _work.SearchAsync(session, $"parent = {parentKey} AND assignee = currentUser() ORDER BY created ASC", SubtaskFields, cancellationToken);
        var allTask = session.Client.CountIssuesAsync($"parent = {parentKey}", cancellationToken);
        var doneTask = session.Client.CountIssuesAsync($"parent = {parentKey} AND statusCategory = Done", cancellationToken);
        await Task.WhenAll(mineTask, allTask, doneTask);
        var mine = mineTask.Result.Issues;
        return new JiraRequestSiblings
        {
            Mine = mine,
            Others = Math.Max(0, allTask.Result - mineTask.Result.Total),
            OthersDone = Math.Max(0, doneTask.Result - mine.Count(x => x.StatusCategory == "done"))
        };
    }

    public Task<JiraIssueTimeline> GetTimelineAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default) =>
        session.Client.GetTimelineAsync(issueKey, cancellationToken);

    public Task<List<JiraIssueMark>> GetMarksAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default) =>
        session.Client.GetMarksAsync(keys, cancellationToken);

    private async Task<JiraWorkSearchResult[]> SearchChunksAsync(JiraSession session, string jql, IEnumerable<string> keys, IReadOnlyList<string>? fields, CancellationToken cancellationToken) =>
        await Task.WhenAll(keys.Where(JiraWorkService.IsValidKey).Chunk(MaxKeys)
            .Select(chunk => _work.SearchAsync(session, string.Format(CultureInfo.InvariantCulture, jql, string.Join(", ", chunk)), fields, cancellationToken)));
}
