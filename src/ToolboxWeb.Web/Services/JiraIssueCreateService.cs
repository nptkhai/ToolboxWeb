using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Creates one issue in a branch of the Project tree: right under a project, or under one of its
/// epics. The branch is checked again here, so the page can never put an issue into another project
/// or under something that is not an epic.
/// Never makes the same one twice, like <see cref="JiraSubtaskService"/>: before creating, and
/// whenever Jira's answer is lost, it looks for an issue of this account with the same title whose
/// number is higher than the last one when the dialog opened. The search index can be behind, so the
/// next numbers are read one by one too.
/// </summary>
public interface IJiraIssueCreateService
{
    /// <param name="epicKey">The epic the issue goes under; empty for the project itself.</param>
    /// <param name="full">Also what only the dialog needs: the epic, the last number and the account's recent issues.</param>
    Task<JiraIssueForm> GetFormAsync(JiraSession session, string project, string? epicKey, bool full, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation: a browser that goes away must not leave a write half done and unrecorded.</summary>
    Task<JiraIssueResult> CreateAsync(JiraSession session, string userId, JiraIssueRequest request);
}

public sealed partial class JiraIssueCreateService : IJiraIssueCreateService
{
    // How many issue numbers after the last known one are read when an answer was lost.
    private const int NumbersToProbe = 20;
    private const int ProbesAtOnce = 5;

    // How long to wait before each look for an issue whose creation was not answered.
    private static readonly TimeSpan[] LookAfter = [TimeSpan.Zero, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)];

    // One creation at a time per project: a second click or window waits, then finds what the first one made.
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly IJiraWorkService _work;
    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly ILogger<JiraIssueCreateService> _logger;

    public JiraIssueCreateService(IJiraWorkService work, IActivityLogService activityLog, IStringLocalizer<SharedResource> localizer, ILogger<JiraIssueCreateService> logger)
    {
        _work = work;
        _activityLog = activityLog;
        _localizer = localizer;
        _logger = logger;
    }

    // Jira user names: no control characters, nothing long.
    [GeneratedRegex(@"^[^\p{C}]{1,120}$")]
    private static partial Regex UserName();

    /// <summary>Well-formed keys of one project, one line of title within Jira's length, Jira's notation for time, an ISO date.</summary>
    public static bool IsValid(JiraIssueRequest? request) =>
        request is not null
        && JiraWorkService.IsValidKey(request.Project)
        && (string.IsNullOrEmpty(request.EpicKey) || JiraWorkService.IsValidKey(request.EpicKey))
        && request.TypeId is { Length: > 0 and <= 40 }
        && request.Summary is { } summary && summary.Trim().Length is > 0 and <= JiraSubtaskService.MaxTitleLength && !summary.Any(char.IsControl)
        && (request.PriorityId?.Length ?? 0) <= 40
        && (string.IsNullOrEmpty(request.Estimate) || JiraSubtaskService.IsEstimate(request.Estimate))
        && (string.IsNullOrEmpty(request.DueDate) || DateTime.TryParseExact(request.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        && (request.Description?.Length ?? 0) <= JiraSubtaskService.MaxDescriptionLength
        && (string.IsNullOrEmpty(request.AssigneeName) || UserName().IsMatch(request.AssigneeName))
        && request.LastNumber >= 0;

    public async Task<JiraIssueForm> GetFormAsync(JiraSession session, string project, string? epicKey, bool full, CancellationToken cancellationToken = default)
    {
        var form = await session.Client.GetIssueFormAsync(project, cancellationToken);
        if (!full)
        {
            return form;
        }

        var lastTask = session.Client.GetLastNumberAsync(project, cancellationToken);
        var recentTask = RecentAsync(session, project, cancellationToken);
        var epicTask = string.IsNullOrEmpty(epicKey) ? Task.FromResult<JiraWorkIssue?>(null) : _work.GetRowAsync(session, epicKey, cancellationToken);
        var meTask = session.Client.GetMyNameAsync(cancellationToken);
        await Task.WhenAll(lastTask, recentTask, epicTask, meTask);
        form.Me = meTask.Result;
        form.LastNumber = lastTask.Result;
        form.Recent = recentTask.Result.Select(x => new JiraSubtaskRef(x.Key, x.Summary, x.Status)).ToList();
        form.Epic = epicTask.Result;
        return form;
    }

    public async Task<JiraIssueResult> CreateAsync(JiraSession session, string userId, JiraIssueRequest request)
    {
        var gate = Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(session.BaseUrl + "|" + request.Project) % Gates.Length];
        await gate.WaitAsync();
        try
        {
            return await CreateOnceAsync(session, userId, request);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<JiraIssueResult> CreateOnceAsync(JiraSession session, string userId, JiraIssueRequest request)
    {
        // Nothing is sent before Jira has said what is there: a failed read here creates nothing.
        string? key;
        try
        {
            key = await FindAsync(session, request);
            if (key is null && !request.CheckOnly && await RefusalAsync(session, request) is { } refusal)
            {
                return new JiraIssueResult { Outcome = JiraSubtaskResult.Failed, Message = refusal };
            }
        }
        catch (Exception ex)
        {
            return request.CheckOnly
                ? new JiraIssueResult { Outcome = JiraSubtaskResult.Unknown, Message = _localizer["JiraTree.Create.UnknownUnread"].Value }
                : new JiraIssueResult { Outcome = JiraSubtaskResult.Failed, Message = Message(ex) };
        }

        if (key is not null)
        {
            return await FinishAsync(session, userId, request, key, JiraSubtaskResult.Found);
        }

        if (request.CheckOnly)
        {
            return new JiraIssueResult { Outcome = JiraSubtaskResult.Missing, Message = _localizer["JiraTree.Create.Missing"].Value };
        }

        try
        {
            key = await session.Client.CreateIssueAsync(new JiraNewIssue
            {
                Project = request.Project!,
                EpicKey = request.EpicKey ?? string.Empty,
                IssueTypeId = request.TypeId!,
                Summary = request.Summary!.Trim(),
                PriorityId = request.PriorityId ?? string.Empty,
                Estimate = request.Estimate ?? string.Empty,
                DueDate = request.DueDate ?? string.Empty,
                Description = request.Description ?? string.Empty,
                AssigneeName = request.AssigneeName ?? string.Empty
            });
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500 && ex.StatusCode != HttpStatusCode.RequestTimeout)
        {
            // Jira answered and refused.
            return new JiraIssueResult { Outcome = JiraSubtaskResult.Failed, Message = Message(ex) };
        }
        catch (Exception ex)
        {
            // No answer, or one that says nothing (a proxy's error page): the issue may exist.
            _logger.LogWarning("Creating a Jira issue was not answered ({Error}); looking for it instead.", ex.GetType().Name);
            var (looked, found) = await LookAsync(session, request);
            if (found is null)
            {
                return new JiraIssueResult
                {
                    Outcome = JiraSubtaskResult.Unknown,
                    Message = _localizer[looked ? "JiraTree.Create.UnknownNotYet" : "JiraTree.Create.UnknownUnread"].Value
                };
            }

            key = found;
        }

        return await FinishAsync(session, userId, request, key, JiraSubtaskResult.Created);
    }

    private async Task<(bool Looked, string? Key)> LookAsync(JiraSession session, JiraIssueRequest request)
    {
        var looked = false;
        foreach (var wait in LookAfter)
        {
            await Task.Delay(wait);
            try
            {
                var found = await FindAsync(session, request);
                looked = true;
                if (found is not null)
                {
                    return (true, found);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not look for a Jira issue after an unanswered creation ({Error}).", ex.GetType().Name);
            }
        }

        return (looked, null);
    }

    // An issue of this account with this title, made after the dialog opened.
    private async Task<string?> FindAsync(JiraSession session, JiraIssueRequest request)
    {
        var project = request.Project!;
        var title = request.Summary!;
        var recent = await RecentAsync(session, project, CancellationToken.None);
        if (recent.FirstOrDefault(x => NumberOf(x.Key) > request.LastNumber && JiraSubtaskService.SameTitle(x.Summary, title)) is { } indexed)
        {
            return indexed.Key;
        }

        // Read by key, not from the search index: one made a moment ago is there already.
        var me = await session.Client.GetMyNameAsync();
        for (var start = 1; start <= NumbersToProbe; start += ProbesAtOnce)
        {
            var issues = await Task.WhenAll(Enumerable.Range(request.LastNumber + start, ProbesAtOnce)
                .Select(number => session.Client.GetWorkIssueAsync(project + "-" + number.ToString(CultureInfo.InvariantCulture))));
            if (issues.FirstOrDefault(x => x is { Subtask: false }
                && JiraSubtaskService.SameTitle(x.Summary, title)
                && string.Equals(x.Project, project, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.CreatorName, me, StringComparison.OrdinalIgnoreCase)) is { } made)
            {
                return made.Key;
            }

            if (issues.All(x => x is null))
            {
                break;
            }
        }

        return null;
    }

    private async Task<List<JiraWorkIssue>> RecentAsync(JiraSession session, string project, CancellationToken cancellationToken) =>
        (await _work.SearchAsync(
            session,
            $"project = \"{project}\" AND issuetype in standardIssueTypes() AND creator = currentUser() AND created >= -1d ORDER BY created DESC",
            null,
            cancellationToken)).Issues;

    private static int NumberOf(string key) =>
        int.TryParse(key[(key.LastIndexOf('-') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    // Why the request does not fit the branch and the create screen as they are now; null when it does.
    private async Task<string?> RefusalAsync(JiraSession session, JiraIssueRequest request)
    {
        var form = await session.Client.GetIssueFormAsync(request.Project!);
        if (form.Types.FirstOrDefault(x => x.Id == request.TypeId) is not { } type)
        {
            return _localizer["JiraTree.Create.NotAllowed", request.Project!].Value;
        }

        if (!string.IsNullOrEmpty(request.EpicKey))
        {
            var epic = await session.Client.GetWorkIssueAsync(request.EpicKey);
            if (epic is null || !JiraClient.IsEpic(epic.IssueType) || !string.Equals(epic.Project, request.Project, StringComparison.OrdinalIgnoreCase))
            {
                return _localizer["JiraTree.Create.WrongBranch", request.EpicKey, request.Project!].Value;
            }

            if (!type.TakesEpic)
            {
                return _localizer["JiraTree.Create.NoEpicField", type.Name].Value;
            }
        }

        if (type.OtherRequired.Count > 0)
        {
            return _localizer["JiraTree.Create.OtherRequired", type.Name, string.Join(", ", type.OtherRequired)].Value;
        }

        // Values of a list that changed since the dialog opened, or a field that is not on the screen.
        var fits = (string.IsNullOrEmpty(request.PriorityId) || type.Priorities.Any(x => x.Id == request.PriorityId))
            && (string.IsNullOrEmpty(request.Estimate) || type.Fields.Contains("timetracking"))
            && (string.IsNullOrEmpty(request.DueDate) || type.Fields.Contains("duedate"))
            && (string.IsNullOrEmpty(request.Description) || type.Fields.Contains("description"))
            && (string.IsNullOrEmpty(request.AssigneeName) || type.Fields.Contains("assignee"));
        return fits ? null : _localizer["JiraTree.Create.FormChanged"].Value;
    }

    // It exists: record it once and read it back.
    private async Task<JiraIssueResult> FinishAsync(JiraSession session, string userId, JiraIssueRequest request, string key, string outcome)
    {
        try
        {
            if (!await _activityLog.HasAsync(userId, ActivityActionType.Create, ActivityEntityType.JiraIssue, key))
            {
                await _activityLog.LogAsync(
                    userId,
                    ActivityActionType.Create,
                    ActivityEntityType.JiraIssue,
                    key,
                    _localizer["ActivityLog.JiraIssueCreated", key, string.IsNullOrEmpty(request.EpicKey) ? request.Project! : request.EpicKey].Value);
            }
        }
        catch (Exception ex)
        {
            // It is in Jira: a missing entry here must not read as a failed creation.
            _logger.LogError(ex, "Could not record a created Jira issue.");
        }

        JiraWorkIssue? issue = null;
        try
        {
            issue = await session.Client.GetWorkIssueAsync(key);
        }
        catch (Exception ex)
        {
            // The page reads the project again instead.
            _logger.LogWarning("Could not read a new Jira issue back ({Error}).", ex.GetType().Name);
        }

        return new JiraIssueResult
        {
            Outcome = outcome,
            Key = key,
            Issue = issue is null ? null : new JiraTreeIssue
            {
                Key = issue.Key,
                Summary = issue.Summary,
                TypeId = issue.IssueTypeId,
                Type = issue.IssueType,
                StatusId = issue.StatusId,
                Status = issue.Status,
                Category = issue.StatusCategory,
                Epic = request.EpicKey ?? string.Empty
            }
        };
    }

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraTree.Create.Failed"].Value,
        _localizer["JiraRequests.Create.Denied"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraTree.Create.Refused"].Value,
        withJiraMessages: true,
        forbidden: _localizer["JiraTree.Create.Forbidden"].Value);
}
