using System.Globalization;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Reads for the Project tree screen (/project-tree.html): a whole project, its subtasks (asked for
/// apart, so the tree shows before they are there), and one branch in full. Writes nothing. The page
/// builds the tree (Content/js/jira-tree-rules.js).
/// </summary>
public interface IJiraTreeService
{
    Task<JiraTreeData> GetIssuesAsync(JiraSession session, string project, CancellationToken cancellationToken = default);

    Task<JiraTreeData> GetSubtasksAsync(JiraSession session, string project, CancellationToken cancellationToken = default);

    Task<JiraBranch> GetBranchAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    Task<List<JiraTreeRow>> GetRowsAsync(JiraSession session, IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default);
}

public sealed class JiraTreeService : IJiraTreeService
{
    /// <summary>The most issues, and the most subtasks, read of one project; the page says so when there are more.</summary>
    public const int MaxIssues = 20000;

    /// <summary>The most rows of the branch table read at once.</summary>
    public const int MaxRows = 50;

    private const int PageSize = 1000;
    private const int PagesAtOnce = 4;

    private readonly IJiraCatalogService _catalogs;

    public JiraTreeService(IJiraCatalogService catalogs)
    {
        _catalogs = catalogs;
    }

    public async Task<JiraTreeData> GetIssuesAsync(JiraSession session, string project, CancellationToken cancellationToken = default)
    {
        var issuesTask = ReadAllAsync(session, project, subtasks: false, cancellationToken);
        var linksTask = session.Client.GetParentLinksAsync(project, cancellationToken);
        await Task.WhenAll(issuesTask, linksTask);
        return ToData(project, issuesTask.Result, linksTask.Result);
    }

    public async Task<JiraTreeData> GetSubtasksAsync(JiraSession session, string project, CancellationToken cancellationToken = default) =>
        ToData(project, await ReadAllAsync(session, project, subtasks: true, cancellationToken), []);

    private static JiraTreeData ToData(string project, JiraTreePage all, List<JiraTreeLink> links) => new()
    {
        Project = project,
        Today = AppClock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Issues = all.Issues,
        Links = links,
        Total = all.Total,
        Truncated = all.Total > MaxIssues
    };

    // The first page tells how many there are; the others are read a few at a time.
    private static async Task<JiraTreePage> ReadAllAsync(JiraSession session, string project, bool subtasks, CancellationToken cancellationToken)
    {
        var first = await session.Client.GetTreePageAsync(project, subtasks, 0, PageSize, cancellationToken);
        // A Jira set to smaller pages gives fewer than asked for: go on from what it gives.
        var size = first.Issues.Count;
        if (size == 0 || size >= first.Total)
        {
            return first;
        }

        var starts = Enumerable.Range(1, (Math.Min(first.Total, MaxIssues) - 1) / size).Select(x => x * size);
        using var gate = new SemaphoreSlim(PagesAtOnce);
        var pages = await Task.WhenAll(starts.Select(async start =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await session.Client.GetTreePageAsync(project, subtasks, start, size, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }));
        return new JiraTreePage(first.Issues.Concat(pages.SelectMany(x => x.Issues)).DistinctBy(x => x.Key).ToList(), first.Total);
    }

    public async Task<JiraBranch> GetBranchAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl, cancellationToken);
        var branch = await session.Client.GetBranchAsync(issueKey, cancellationToken);
        Complete(branch.Row, rules);
        return branch;
    }

    public async Task<List<JiraTreeRow>> GetRowsAsync(JiraSession session, IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl, cancellationToken);
        var rows = await session.Client.GetTreeRowsAsync(issueKeys, cancellationToken);
        rows.ForEach(row => Complete(row, rules));
        return rows;
    }

    private static void Complete(JiraTreeRow row, JiraRules rules)
    {
        JiraWorkService.Complete(row.Issue, rules);
        row.EstimateHours = Math.Round(row.EstimateSeconds / 3600m, 2);
        row.SpentHours = Math.Round(row.SpentSeconds / 3600m, 2);
        row.LeftHours = Math.Round(row.LeftSeconds / 3600m, 2);
    }
}
