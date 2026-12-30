using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>
/// The issues of the AI work screen as Jira has them (the person's own, or those of a query, each
/// with everybody's subtasks), and what the person chose for each. Jira is only read.
/// </summary>
public interface IAgentIssueService
{
    Task<AgentWorkJiraList> ReadAsync(JiraSession session, AgentWorkJiraRequest? request, CancellationToken cancellationToken = default);

    /// <summary>The person's favourite filters in Jira, to pick a query from.</summary>
    Task<IReadOnlyList<JiraFilter>> GetFiltersAsync(JiraSession session, CancellationToken cancellationToken = default);

    Task<AgentWorkChoices> GetChoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>The batches that are not at their end: issue → the step they go to.</summary>
    Task<IReadOnlyDictionary<string, int>> GetTargetsAsync(CancellationToken cancellationToken = default);

    Task<AgentWorkChoice> SaveChoiceAsync(AgentWorkChoiceRequest? request, CancellationToken cancellationToken = default);
}

public sealed class AgentIssueService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IJiraWorkService jira,
    IStringLocalizer<SharedResource> localizer) : IAgentIssueService
{
    /// <summary>The most issues a query brings onto the screen.</summary>
    public const int MaxFound = 500;
    private const int MaxKeys = 2000;
    private const int ParentsAtOnce = 50;
    private const int MaxSources = 20;

    /// <summary>How long a finished subtask of mine still brings its open parent onto the list, in days.</summary>
    private const int FinishedDays = 90;

    public async Task<AgentWorkJiraList> ReadAsync(JiraSession session, AgentWorkJiraRequest? request, CancellationToken cancellationToken = default)
    {
        var jql = (request?.Jql ?? string.Empty).Trim();
        if (jql.Length > JiraWorkService.MaxJqlLength)
        {
            throw new AiUserException(localizer["AgentWork.Error.Jql"].Value);
        }

        var meTask = session.Client.GetMyNameAsync(cancellationToken);
        var firstTask = jql.Length > 0
            ? new[] { jira.SearchFirstAsync(session, jql, MaxFound, strict: true, cancellationToken: cancellationToken) }
            : [
                jira.SearchAsync(session, "issuetype in standardIssueTypes() AND assignee = currentUser() AND statusCategory != Done ORDER BY updated DESC", cancellationToken: cancellationToken),
                jira.SearchAsync(session, $"issuetype in subTaskIssueTypes() AND assignee = currentUser() AND (statusCategory != Done OR updated >= -{FinishedDays}d) ORDER BY updated DESC", cancellationToken: cancellationToken)
            ];
        var first = await Task.WhenAll(firstTask);
        var me = await meTask;
        var found = first.SelectMany(x => x.Issues).ToList();
        var issues = found.Where(x => !x.Subtask).DistinctBy(x => x.Key).ToDictionary(x => x.Key, StringComparer.Ordinal);
        // The AI works on the parent: a subtask that was found stands for it.
        var listed = found.Select(x => x.Subtask && x.Parent.Length > 0 ? x.Parent : x.Key).ToHashSet(StringComparer.Ordinal);

        var asked = (request?.Keys ?? []).Where(DossierReader.IsKey).Take(MaxKeys).ToHashSet(StringComparer.Ordinal);
        var rest = await ChunksAsync(session, "key in ({0})", listed.Union(asked).Where(x => !issues.ContainsKey(x)), cancellationToken);
        foreach (var issue in rest.SelectMany(x => x.Issues))
        {
            // An issue that was moved answers under its new key; the files still have the old one.
            issues.TryAdd(issue.Key, issue);
        }

        var children = (await Task.WhenAll(issues.Keys.Where(JiraWorkService.IsValidKey).Chunk(ParentsAtOnce).Select(x => ChildrenAsync(session, x, cancellationToken)))).SelectMany(x => x).ToList();
        var subtasks = children.SelectMany(x => x.Issues).DistinctBy(x => x.Key).ToLookup(x => x.Parent, StringComparer.Ordinal);
        bool Mine(JiraWorkIssue x) => x.AssigneeName.Length > 0 && x.AssigneeName.Equals(me, StringComparison.OrdinalIgnoreCase);
        var rows = issues.Values.Select(x => new AgentWorkJira(
            x.Key, x.Summary, x.Status, x.StatusCategory, x.IssueType, x.Priority, x.Assignee, Mine(x), x.DueDate, x.DaysLate, x.EstimateHours, x.LoggedHours,
            subtasks[x.Key].OrderBy(y => Number(y.Key)).Select(y => new AgentWorkSubtask(y.Key, y.Summary, y.Status, y.StatusCategory, y.Assignee, Mine(y), y.DueDate, y.DaysLate, y.EstimateHours, y.LoggedHours)).ToList())).ToList();

        var mineOnly = jql.Length > 0 && request?.MineOnly == true;
        var shown = rows.Where(x => listed.Contains(x.Key) && (jql.Length > 0
            ? !mineOnly || x.Mine || x.Subtasks.Any(y => y.Mine)
            // A finished parent is over, unless work of mine is still open under it.
            : x.StatusCategory != "done" || x.Subtasks.Any(y => y.Mine && y.StatusCategory != "done"))).Select(x => x.Key).ToList();
        var kept = shown.Concat(asked).ToHashSet(StringComparer.Ordinal);
        var all = first.Concat(rest).Concat(children).ToList();
        return new AgentWorkJiraList(rows.Where(x => kept.Contains(x.Key)).ToList(), shown, first.Any(x => x.Truncated), all.SelectMany(x => x.Warnings).Distinct().ToList());
    }

    /// <summary>The subtasks of these issues. A few issues have hundreds: when one answer does not hold them all, half of the issues are asked for at a time.</summary>
    private async Task<IReadOnlyList<JiraWorkSearchResult>> ChildrenAsync(JiraSession session, string[] parents, CancellationToken cancellationToken)
    {
        var found = await jira.SearchAsync(session, $"parent in ({string.Join(", ", parents)})", cancellationToken: cancellationToken);
        if (!found.Truncated || parents.Length == 1)
        {
            return [found];
        }

        var half = parents.Length / 2;
        return [.. await ChildrenAsync(session, parents[..half], cancellationToken), .. await ChildrenAsync(session, parents[half..], cancellationToken)];
    }

    private async Task<JiraWorkSearchResult[]> ChunksAsync(JiraSession session, string query, IEnumerable<string> keys, CancellationToken cancellationToken) =>
        await Task.WhenAll(keys.Where(JiraWorkService.IsValidKey).Chunk(AgentWorkService.JiraPage)
            .Select(x => jira.SearchAsync(session, string.Format(System.Globalization.CultureInfo.InvariantCulture, query, string.Join(", ", x)), cancellationToken: cancellationToken)));

    private static int Number(string key) => int.TryParse(key.AsSpan(key.LastIndexOf('-') + 1), out var number) ? number : 0;

    public async Task<IReadOnlyList<JiraFilter>> GetFiltersAsync(JiraSession session, CancellationToken cancellationToken = default) =>
        (await session.Client.GetFavouriteFiltersAsync(cancellationToken)).Where(x => x.Jql.Length > 0).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public async Task<AgentWorkChoices> GetChoicesAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var rows = await db.AgentIssues.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(cancellationToken);
        // One with blanks to fill in needs the prompt screen: here nobody would be asked for them.
        var prompts = await db.PromptTemplates.AsNoTracking().Where(x => x.UserId == userId && !x.Content.Contains("{{"))
            .OrderByDescending(x => x.IsPinned).ThenBy(x => x.Name).Select(x => new AgentWorkPrompt(x.Id, x.Name)).ToListAsync(cancellationToken);
        return new AgentWorkChoices(rows.Select(Of).ToList(), prompts);
    }

    public async Task<IReadOnlyDictionary<string, int>> GetTargetsAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        return await db.AgentIssues.AsNoTracking().Where(x => x.UserId == userId && x.TargetStep != null).ToDictionaryAsync(x => x.IssueKey, x => x.TargetStep!.Value, cancellationToken);
    }

    public async Task<AgentWorkChoice> SaveChoiceAsync(AgentWorkChoiceRequest? request, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var sources = (request?.Sources ?? []).Select(x => (x ?? string.Empty).Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (request?.Key is not { } key || !DossierReader.IsKey(key) || key.Length > 60 || sources.Count > MaxSources || sources.Any(x => x.Length > 80 || x.Contains(','))
            || (request.Workflow is { Length: > 0 } flow && AgentWorkflow.Find(flow) is null)
            || (request.PromptId is { } prompt && !await db.PromptTemplates.AnyAsync(x => x.Id == prompt && x.UserId == userId, cancellationToken)))
        {
            throw new AiUserException(localizer["AgentWork.Error.Run.Input"].Value);
        }

        var row = await db.AgentIssues.FirstOrDefaultAsync(x => x.UserId == userId && x.IssueKey == key, cancellationToken);
        if (row is null)
        {
            db.AgentIssues.Add(row = new AgentIssue { UserId = userId, IssueKey = key });
        }

        (row.Workflow, row.Sources, row.PromptTemplateId) = (request.Workflow ?? string.Empty, string.Join(',', sources), request.PromptId);
        row.TargetStep = request.EndBatch || request.Closed ? null : row.TargetStep;
        row.ClosedAt = request.Closed ? row.ClosedAt ?? DateTime.UtcNow : null;
        await db.SaveChangesAsync(cancellationToken);
        return Of(row);
    }

    private static AgentWorkChoice Of(AgentIssue x) =>
        new(x.IssueKey, AgentWorkflow.Find(x.Workflow)?.Id ?? string.Empty, x.Sources.Split(',', StringSplitOptions.RemoveEmptyEntries), x.PromptTemplateId, x.TargetStep, x.ClosedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null);
}
