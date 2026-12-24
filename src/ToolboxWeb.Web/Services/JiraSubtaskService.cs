using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Creates subtasks from the Requests screen, one per call, and moves each on to "In Progress".
/// Never makes the same one twice: before creating, and whenever Jira's answer is lost (timeout,
/// broken connection, 5xx), it reads the parent's own list of subtasks and takes one of this
/// account with the same title that was not there when the dialog opened. When Jira cannot be read
/// either, the outcome is "unknown" and the page has to look again before another try.
/// </summary>
public interface IJiraSubtaskService
{
    Task<JiraSubtaskForm> GetFormAsync(JiraSession session, string parentKey, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation: a browser that goes away must not leave a write half done and unrecorded.</summary>
    Task<JiraSubtaskResult> CreateAsync(JiraSession session, string userId, JiraSubtaskRequest request);
}

public sealed partial class JiraSubtaskService : IJiraSubtaskService
{
    /// <summary>The most subtasks one dialog creates (one call each).</summary>
    public const int MaxTitles = 10;

    /// <summary>The most parents picked up at once (one call each).</summary>
    public const int MaxParents = 20;

    /// <summary>Jira's own limit of a title.</summary>
    public const int MaxTitleLength = 255;

    /// <summary>Jira's default limit of a text field.</summary>
    public const int MaxDescriptionLength = 32767;

    private const int MaxKnown = 1000;

    // How long to wait before each look for a subtask whose creation was not answered.
    private static readonly TimeSpan[] LookAfter = [TimeSpan.Zero, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)];

    // One creation at a time per parent: a second click or window waits, then finds what the first one made.
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly IJiraWorkService _work;
    private readonly IJiraTransitionService _transitions;
    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly ILogger<JiraSubtaskService> _logger;

    public JiraSubtaskService(
        IJiraWorkService work,
        IJiraTransitionService transitions,
        IActivityLogService activityLog,
        IStringLocalizer<SharedResource> localizer,
        ILogger<JiraSubtaskService> logger)
    {
        _work = work;
        _transitions = transitions;
        _activityLog = activityLog;
        _localizer = localizer;
        _logger = logger;
    }

    // Units from large to small, each once: "1w 2d 4h 30m".
    [GeneratedRegex("^(?=.)([1-9][0-9]{0,3}w)?( ?[1-9][0-9]{0,3}d)?( ?[1-9][0-9]{0,3}h)?( ?[1-9][0-9]{0,3}m)?$")]
    private static partial Regex Estimate();

    /// <summary>Jira's own notation for time: "4h", "1d 2h".</summary>
    internal static bool IsEstimate(string value) => Estimate().IsMatch(value);

    /// <summary>Well-formed keys, one line of title within Jira's length, Jira's notation for time, an ISO date.</summary>
    public static bool IsValid(JiraSubtaskRequest? request) =>
        request is not null
        && JiraWorkService.IsValidKey(request.ParentKey)
        && request.Summary is { } summary && summary.Trim().Length is > 0 and <= MaxTitleLength && !summary.Any(char.IsControl)
        && (request.TypeId?.Length ?? 0) <= 40
        && (request.PriorityId?.Length ?? 0) <= 40
        && (string.IsNullOrEmpty(request.Estimate) || IsEstimate(request.Estimate))
        && (string.IsNullOrEmpty(request.DueDate) || DateTime.TryParseExact(request.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        && (request.Description?.Length ?? 0) <= MaxDescriptionLength
        && request.Known is { Count: <= MaxKnown } known && known.All(JiraWorkService.IsValidKey);

    public Task<JiraSubtaskForm> GetFormAsync(JiraSession session, string parentKey, CancellationToken cancellationToken = default) =>
        session.Client.GetSubtaskFormAsync(parentKey, cancellationToken);

    public async Task<JiraSubtaskResult> CreateAsync(JiraSession session, string userId, JiraSubtaskRequest request)
    {
        var gate = Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(session.BaseUrl + "|" + request.ParentKey) % Gates.Length];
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

    private async Task<JiraSubtaskResult> CreateOnceAsync(JiraSession session, string userId, JiraSubtaskRequest request)
    {
        var parentKey = request.ParentKey!;
        var summary = request.Summary!.Trim();

        // Nothing is sent before Jira has said what is there: a failed read here creates nothing.
        string? key;
        JiraSubtaskForm? form = null;
        try
        {
            if (!request.CheckOnly)
            {
                form = await session.Client.GetSubtaskFormAsync(parentKey);
            }

            key = await FindAsync(session, form?.Subtasks ?? await session.Client.GetSubtasksOfAsync(parentKey), summary, request.Known);
        }
        catch (Exception ex)
        {
            return request.CheckOnly
                ? new JiraSubtaskResult { Outcome = JiraSubtaskResult.Unknown, Message = _localizer["JiraRequests.Create.UnknownUnread"].Value }
                : new JiraSubtaskResult { Outcome = JiraSubtaskResult.Failed, Message = Message(ex) };
        }

        if (key is not null)
        {
            return await FinishAsync(session, userId, request, key, JiraSubtaskResult.Found);
        }

        if (form is null)
        {
            return new JiraSubtaskResult { Outcome = JiraSubtaskResult.Missing, Message = _localizer["JiraRequests.Create.Missing"].Value };
        }

        if (Refusal(form, request) is { } refusal)
        {
            return new JiraSubtaskResult { Outcome = JiraSubtaskResult.Failed, Message = refusal };
        }

        try
        {
            key = await session.Client.CreateSubtaskAsync(new JiraNewSubtask
            {
                Project = form.Project,
                ParentKey = form.ParentKey,
                IssueTypeId = form.IssueTypeId,
                Summary = summary,
                TypeField = form.TypeField,
                TypeId = request.TypeId ?? string.Empty,
                PriorityId = request.PriorityId ?? string.Empty,
                Estimate = request.Estimate ?? string.Empty,
                DueDate = request.DueDate ?? string.Empty,
                Description = request.Description ?? string.Empty,
                AssignToMe = form.Fields.Contains("assignee")
            });
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500 && ex.StatusCode != HttpStatusCode.RequestTimeout)
        {
            // Jira answered and refused.
            return new JiraSubtaskResult { Outcome = JiraSubtaskResult.Failed, Message = Message(ex) };
        }
        catch (Exception ex)
        {
            // No answer, or one that says nothing (a proxy's error page): the subtask may exist.
            _logger.LogWarning("Creating a Jira subtask was not answered ({Error}); reading the parent instead.", ex.GetType().Name);
            var (looked, found) = await LookAsync(session, parentKey, summary, request.Known);
            if (found is null)
            {
                return new JiraSubtaskResult
                {
                    Outcome = JiraSubtaskResult.Unknown,
                    Message = _localizer[looked ? "JiraRequests.Create.UnknownNotYet" : "JiraRequests.Create.UnknownUnread"].Value
                };
            }

            key = found;
        }

        return await FinishAsync(session, userId, request, key, JiraSubtaskResult.Created);
    }

    private async Task<(bool Looked, string? Key)> LookAsync(JiraSession session, string parentKey, string summary, List<string> known)
    {
        var looked = false;
        foreach (var wait in LookAfter)
        {
            await Task.Delay(wait);
            try
            {
                var found = await FindAsync(session, await session.Client.GetSubtasksOfAsync(parentKey), summary, known);
                looked = true;
                if (found is not null)
                {
                    return (true, found);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read the parent after an unanswered creation ({Error}).", ex.GetType().Name);
            }
        }

        return (looked, null);
    }

    // A subtask of the parent with this title that this account made after the dialog opened.
    private static async Task<string?> FindAsync(JiraSession session, List<JiraSubtaskRef> subtasks, string summary, List<string> known)
    {
        var before = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in subtasks.Where(x => !before.Contains(x.Key) && SameTitle(x.Summary, summary)))
        {
            var issue = await session.Client.GetWorkIssueAsync(candidate.Key);
            if (issue is not null && string.Equals(issue.CreatorName, await session.Client.GetMyNameAsync(), StringComparison.OrdinalIgnoreCase))
            {
                return issue.Key;
            }
        }

        return null;
    }

    internal static bool SameTitle(string a, string b) =>
        string.Equals(Regex.Replace(a.Trim(), @"\s+", " "), Regex.Replace(b.Trim(), @"\s+", " "), StringComparison.OrdinalIgnoreCase);

    // Why the request does not fit what the parent and the create screen are now; null when it does.
    private string? Refusal(JiraSubtaskForm form, JiraSubtaskRequest request)
    {
        if (form.ParentIsSubtask)
        {
            return _localizer["JiraRequests.Create.ParentIsSubtask"].Value;
        }

        if (form.IssueTypeId.Length == 0)
        {
            return _localizer["JiraRequests.Create.NotAllowed", form.Project].Value;
        }

        if (form.OtherRequired.Count > 0)
        {
            return _localizer["JiraRequests.Create.OtherRequired", string.Join(", ", form.OtherRequired)].Value;
        }

        // Values of a list that changed since the dialog opened, or a field that is not on the screen.
        var fits = (string.IsNullOrEmpty(request.TypeId) || form.Types.Any(x => x.Id == request.TypeId))
            && (string.IsNullOrEmpty(request.PriorityId) || form.Priorities.Any(x => x.Id == request.PriorityId))
            && (string.IsNullOrEmpty(request.Estimate) || form.Fields.Contains("timetracking"))
            && (string.IsNullOrEmpty(request.DueDate) || form.Fields.Contains("duedate"))
            && (string.IsNullOrEmpty(request.Description) || form.Fields.Contains("description"));
        return fits ? null : _localizer["JiraRequests.Create.FormChanged"].Value;
    }

    // It exists: record it once, start it when asked, and read it back.
    private async Task<JiraSubtaskResult> FinishAsync(JiraSession session, string userId, JiraSubtaskRequest request, string key, string outcome)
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
                    _localizer["ActivityLog.JiraSubtaskCreated", key, request.ParentKey!].Value);
            }
        }
        catch (Exception ex)
        {
            // It is in Jira: a missing entry here must not read as a failed creation.
            _logger.LogError(ex, "Could not record a created Jira subtask.");
        }

        var startError = request.Start ? await StartAsync(session, userId, key) : null;
        JiraWorkIssue? issue = null;
        try
        {
            issue = await _work.GetRowAsync(session, key);
        }
        catch (Exception ex)
        {
            // The page reads its list again instead.
            _logger.LogWarning("Could not read a new Jira subtask back ({Error}).", ex.GetType().Name);
        }

        return new JiraSubtaskResult { Outcome = outcome, Key = key, StartError = startError, Issue = issue };
    }

    // To "In Progress", or to the only working status Jira offers; one that is past "to do" stays where it is.
    private async Task<string?> StartAsync(JiraSession session, string userId, string key)
    {
        try
        {
            var issue = await session.Client.GetWorkIssueAsync(key);
            if (issue is { StatusCategory: "indeterminate" or "done" })
            {
                return null;
            }

            var working = (await session.Client.GetTransitionsAsync(key)).Where(x => x.ToCategory == "indeterminate").ToList();
            var step = working.FirstOrDefault(x => string.Equals(x.ToStatus.Trim(), "In Progress", StringComparison.OrdinalIgnoreCase))
                ?? (working.Count == 1 ? working[0] : null);
            if (step is null)
            {
                return _localizer["JiraWorkflow.Move.NotOffered"].Value;
            }

            var results = await _transitions.RunAsync(session, userId, new JiraTransitionRequest
            {
                Items = [new JiraTransitionItem { Key = key, Steps = [new JiraTransitionStep { To = step.ToStatusId, Name = step.Name }] }]
            });
            return results[0].Ok ? null : results[0].Message ?? _localizer["JiraWorkflow.Move.Failed"].Value;
        }
        catch (Exception ex)
        {
            return Message(ex);
        }
    }

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraRequests.Create.Failed"].Value,
        _localizer["JiraRequests.Create.Denied"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraRequests.Create.Refused"].Value,
        withJiraMessages: true,
        forbidden: _localizer["JiraRequests.Create.Forbidden"].Value);
}
