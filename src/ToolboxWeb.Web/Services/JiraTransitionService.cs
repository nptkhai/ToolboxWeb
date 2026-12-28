using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Status changes from the Workflow and Requests screens. Every step is matched, at the moment it is taken,
/// against the steps Jira offers for the issue (by target status, and by name when given), so the
/// page cannot ask for a step Jira would not allow; a multi-step change stops at the first step
/// that fails. Issues are moved one after the other; each moved issue writes one activity entry.
/// </summary>
public interface IJiraTransitionService
{
    Task<List<JiraTransitionOption>> GetOptionsAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Before writing: is each issue still where the page saw it, and does Jira offer its first step now?</summary>
    Task<List<JiraTransitionCheck>> CheckAsync(JiraSession session, JiraTransitionRequest request, CancellationToken cancellationToken = default);

    Task<List<JiraTransitionResult>> RunAsync(JiraSession session, string userId, JiraTransitionRequest request, CancellationToken cancellationToken = default);
}

public sealed partial class JiraTransitionService : IJiraTransitionService
{
    /// <summary>The most issues one change moves.</summary>
    public const int MaxIssues = 50;

    /// <summary>The most steps one issue takes in one change.</summary>
    public const int MaxSteps = 6;

    private readonly IJiraWorkService _work;
    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;

    public JiraTransitionService(IJiraWorkService work, IActivityLogService activityLog, IStringLocalizer<SharedResource> localizer)
    {
        _work = work;
        _activityLog = activityLog;
        _localizer = localizer;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*-[0-9]+$")]
    private static partial Regex IssueKey();

    /// <summary>Keys well formed, at most <see cref="MaxIssues"/> issues of at most <see cref="MaxSteps"/> steps each.</summary>
    public static bool IsValid(JiraTransitionRequest? request) =>
        request?.Items is { Count: > 0 and <= MaxIssues } items
        && items.All(item => item.Key is not null && IssueKey().IsMatch(item.Key)
            && item.Steps is { Count: > 0 and <= MaxSteps }
            && item.Steps.All(step => !string.IsNullOrWhiteSpace(step.To) && step.To.Length <= 40 && (step.Name?.Length ?? 0) <= 255))
        && items.Select(item => item.Key!.ToUpperInvariant()).Distinct().Count() == items.Count
        && (request.ResolutionId is null || request.ResolutionId.Length <= 40);

    public Task<List<JiraTransitionOption>> GetOptionsAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default) =>
        session.Client.GetTransitionsAsync(issueKey, cancellationToken);

    public async Task<List<JiraTransitionCheck>> CheckAsync(JiraSession session, JiraTransitionRequest request, CancellationToken cancellationToken = default)
    {
        var current = await CurrentAsync(session, request.Items.Select(x => x.Key!), cancellationToken);
        var checks = new List<JiraTransitionCheck>();
        foreach (var item in request.Items)
        {
            var key = item.Key!;
            if (!current.TryGetValue(key, out var issue))
            {
                checks.Add(new JiraTransitionCheck { Key = key, Message = _localizer["JiraWorkflow.Move.NotFound"].Value });
                continue;
            }

            if (!string.IsNullOrEmpty(item.From) && issue.StatusId != item.From)
            {
                checks.Add(new JiraTransitionCheck { Key = key, Message = _localizer["JiraWorkflow.Move.Moved", issue.Status].Value });
                continue;
            }

            try
            {
                var options = await session.Client.GetTransitionsAsync(key, cancellationToken);
                var option = Pick(options, item.Steps[0]);
                if (option is null)
                {
                    checks.Add(new JiraTransitionCheck { Key = key, Message = _localizer["JiraWorkflow.Move.NotOffered"].Value });
                }
                else if (option.OtherRequired.Count > 0)
                {
                    checks.Add(new JiraTransitionCheck { Key = key, Message = _localizer["JiraWorkflow.Move.NeedsFields", string.Join(", ", option.OtherRequired)].Value });
                }
                else
                {
                    checks.Add(new JiraTransitionCheck { Key = key, Ok = true, NeedsResolution = option.NeedsResolution, OffersResolution = option.HasResolution });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                checks.Add(new JiraTransitionCheck { Key = key, Message = Message(ex) });
            }
        }

        return checks;
    }

    public async Task<List<JiraTransitionResult>> RunAsync(JiraSession session, string userId, JiraTransitionRequest request, CancellationToken cancellationToken = default)
    {
        var results = new List<JiraTransitionResult>();
        var statusNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in request.Items)
        {
            var key = item.Key!;
            var done = 0;
            string? error = null;
            var path = new List<string>();
            foreach (var step in item.Steps)
            {
                try
                {
                    var options = await session.Client.GetTransitionsAsync(key, cancellationToken);
                    var option = Pick(options, step);
                    if (option is null)
                    {
                        error = _localizer["JiraWorkflow.Move.NotOffered"].Value;
                        break;
                    }

                    if (option.OtherRequired.Count > 0)
                    {
                        error = _localizer["JiraWorkflow.Move.NeedsFields", string.Join(", ", option.OtherRequired)].Value;
                        break;
                    }

                    if (option.NeedsResolution && string.IsNullOrEmpty(request.ResolutionId))
                    {
                        error = _localizer["JiraWorkflow.Move.NeedsResolution"].Value;
                        break;
                    }

                    await session.Client.TransitionAsync(key, option.Id, option.HasResolution ? request.ResolutionId : null, option.NeedsSummary, cancellationToken);
                    statusNames[option.ToStatusId] = option.ToStatus;
                    path.Add(option.ToStatus);
                    done++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = Message(ex);
                    break;
                }
            }

            if (done > 0)
            {
                await _activityLog.LogAsync(
                    userId,
                    ActivityActionType.Update,
                    ActivityEntityType.JiraIssue,
                    key,
                    _localizer["ActivityLog.JiraTransition", key, string.Join(" → ", path)].Value);
            }

            results.Add(new JiraTransitionResult { Key = key, Ok = error is null, StepsDone = done, StepsTotal = item.Steps.Count, Message = error });
        }

        // The rows as Jira has them now, so the page shows the real status after the change.
        try
        {
            var current = await CurrentAsync(session, results.Select(x => x.Key), cancellationToken);
            foreach (var result in results)
            {
                result.Issue = current.GetValueOrDefault(result.Key);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The page refreshes the tab instead.
        }

        return results;
    }

    // The step to take: the one leading to the asked status, with the asked name when several do.
    private static JiraTransitionOption? Pick(IReadOnlyList<JiraTransitionOption> options, JiraTransitionStep step)
    {
        var toStatus = options.Where(x => x.ToStatusId == step.To).ToList();
        return toStatus.FirstOrDefault(x => string.Equals(x.Name, step.Name, StringComparison.OrdinalIgnoreCase)) ?? toStatus.FirstOrDefault();
    }

    private async Task<Dictionary<string, JiraWorkIssue>> CurrentAsync(JiraSession session, IEnumerable<string> keys, CancellationToken ct)
    {
        var list = keys.ToList();
        var jql = "key in (" + string.Join(", ", list) + ")";
        var found = await _work.SearchAsync(session, jql, cancellationToken: ct);
        return found.Issues.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
    }

    // Jira's own words when it refuses a step ("Resolution is required."), else the usual message.
    private string Message(Exception ex)
    {
        var text = ex.Message;
        var at = text.IndexOf('{');
        if (at >= 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(text[at..]);
                var parts = new List<string>();
                if (doc.RootElement.TryGetProperty("errorMessages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                {
                    parts.AddRange(messages.EnumerateArray().Select(x => x.GetString()).OfType<string>());
                }

                if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    parts.AddRange(errors.EnumerateObject().Select(x => x.Value.GetString()).OfType<string>());
                }

                if (parts.Count > 0)
                {
                    return string.Join(" ", parts);
                }
            }
            catch (JsonException)
            {
                // Not JSON: the usual message below.
            }
        }

        return JiraErrorHelper.ToUserMessage(
            ex,
            _localizer["JiraWorkflow.Move.Failed"].Value,
            _localizer["Jira.SessionExpired"].Value,
            _localizer["Jira.NotFound"].Value,
            _localizer["Jira.InvalidRequest"].Value,
            withJiraMessages: true,
            forbidden: _localizer["Jira.Forbidden"].Value);
    }
}
