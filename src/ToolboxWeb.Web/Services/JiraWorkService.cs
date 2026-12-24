using System.Globalization;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Reads for the Workflow screen (/workflow.html). The page builds one query per workflow tab from
/// the Workflow catalog and asks only for the tab that is open; the other tabs are only counted.
/// Tones, waiting statuses and late days follow <see cref="JiraRules"/>, like every Jira screen.
/// </summary>
public interface IJiraWorkService
{
    Task<JiraWorkSearchResult> SearchAsync(JiraSession session, string jql, IReadOnlyList<string>? extraFields = null, CancellationToken cancellationToken = default);

    /// <summary>The same for the first issues of a query only.</summary>
    /// <param name="strict">See <see cref="IJiraClient.SearchWorkAsync"/>.</param>
    Task<JiraWorkSearchResult> SearchFirstAsync(JiraSession session, string jql, int maxIssues, IReadOnlyList<string>? extraFields = null, bool strict = false, CancellationToken cancellationToken = default);

    /// <summary>One issue as the lists show it, read by its key; null when Jira has none.</summary>
    Task<JiraWorkIssue?> GetRowAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    /// <summary>One total per query, in the same order; null where Jira refused the query.</summary>
    Task<List<int?>> CountAsync(JiraSession session, IReadOnlyList<string> jqls, CancellationToken cancellationToken = default);

    Task<JiraIssueDetail> GetIssueAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Parents as Jira has them now, with how many subtasks each has and how many are open, anyone's.</summary>
    Task<List<JiraParentState>> GetParentsAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);
}

public sealed class JiraWorkService : IJiraWorkService
{
    /// <summary>The most issues one tab reads; the page says so when there are more.</summary>
    public const int MaxIssuesPerTab = 1000;

    /// <summary>The most queries one count request takes (one per tab).</summary>
    public const int MaxCounts = 40;

    /// <summary>Longer queries are refused before reaching Jira.</summary>
    public const int MaxJqlLength = 60000;

    private const int CountsAtOnce = 4;

    private readonly IJiraCatalogService _catalogs;

    public JiraWorkService(IJiraCatalogService catalogs)
    {
        _catalogs = catalogs;
    }

    public static bool IsValidJql(string? jql) => !string.IsNullOrWhiteSpace(jql) && jql.Length <= MaxJqlLength;

    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= 64 && key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    public Task<JiraWorkSearchResult> SearchAsync(JiraSession session, string jql, IReadOnlyList<string>? extraFields = null, CancellationToken cancellationToken = default) =>
        SearchFirstAsync(session, jql, MaxIssuesPerTab, extraFields, strict: false, cancellationToken);

    public async Task<JiraWorkSearchResult> SearchFirstAsync(JiraSession session, string jql, int maxIssues, IReadOnlyList<string>? extraFields = null, bool strict = false, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl, cancellationToken);
        var result = await session.Client.SearchWorkAsync(jql, maxIssues, extraFields, strict, cancellationToken);
        foreach (var issue in result.Issues)
        {
            Complete(issue, rules);
        }

        return result;
    }

    public async Task<JiraWorkIssue?> GetRowAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl, cancellationToken);
        var issue = await session.Client.GetWorkIssueAsync(issueKey, cancellationToken);
        if (issue is not null)
        {
            Complete(issue, rules);
        }

        return issue;
    }

    // What the lists show that Jira does not send: tone, waiting, hours, days late.
    internal static void Complete(JiraWorkIssue issue, JiraRules rules)
    {
        issue.StatusTone = JiraStatus.Tone(issue.Status, issue.StatusCategory);
        issue.IsWaiting = rules.IsWaiting(issue.Status);
        issue.EstimateHours = issue.EstimateSeconds is > 0 ? Math.Round(issue.EstimateSeconds.Value / 3600m, 2) : null;
        issue.LoggedHours = Math.Round((issue.SpentSeconds ?? 0) / 3600m, 2);
        issue.DaysLate = issue.StatusTone == JiraStatus.Done || issue.IsWaiting
            || !DateTime.TryParseExact(issue.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due)
            ? 0
            : Math.Max(0, (AppClock.Today - due.Date).Days);
    }

    public async Task<List<JiraParentState>> GetParentsAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        var list = string.Join(", ", keys);
        var parentsTask = SearchAsync(session, $"key in ({list})", null, cancellationToken);
        var subtasksTask = SearchAsync(session, $"parent in ({list})", null, cancellationToken);
        await Task.WhenAll(parentsTask, subtasksTask);
        var subtasks = subtasksTask.Result.Issues.ToLookup(x => x.Parent, StringComparer.OrdinalIgnoreCase);
        return parentsTask.Result.Issues
            .Select(x =>
            {
                var open = subtasks[x.Key].Where(y => y.StatusCategory != "done").Select(y => new JiraOpenSubtask(y.Key, y.DueDate)).ToList();
                return new JiraParentState(x, subtasks[x.Key].Count(), open.Count, open);
            })
            .ToList();
    }

    public async Task<List<int?>> CountAsync(JiraSession session, IReadOnlyList<string> jqls, CancellationToken cancellationToken = default)
    {
        var totals = new int?[jqls.Count];
        using var gate = new SemaphoreSlim(CountsAtOnce);
        await Task.WhenAll(jqls.Select(async (jql, index) =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                totals[index] = await session.Client.CountIssuesAsync(jql, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One tab's count failing leaves "–" on that tab only.
                totals[index] = null;
            }
            finally
            {
                gate.Release();
            }
        }));
        return totals.ToList();
    }

    public async Task<JiraIssueDetail> GetIssueAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl, cancellationToken);
        var detail = await session.Client.GetIssueDetailAsync(issueKey, cancellationToken);
        if (detail.Issue is not null)
        {
            Complete(detail.Issue, rules);
        }

        return detail;
    }
}
