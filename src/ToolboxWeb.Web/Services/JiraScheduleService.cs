using System.Globalization;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Extensions;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Reads and writes for the Schedule screen (/schedule.html). A write is one issue at a time: read
/// it, stop when its due date is not the one the page saw, write, read it again. Setting a date
/// twice gives the same result, so an unanswered write is settled by that last read.
/// </summary>
public interface IJiraScheduleService
{
    Task<JiraScheduleData> GetAsync(JiraSession session, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation: a browser that goes away must not leave a write unrecorded.</summary>
    Task<List<JiraScheduleResult>> SaveAsync(JiraSession session, string userId, IReadOnlyList<JiraScheduleChange> changes);
}

public sealed class JiraScheduleService : IJiraScheduleService
{
    /// <summary>The most issues one request writes; the page sends several requests to show progress.</summary>
    public const int MaxChanges = 20;

    /// <summary>How far back finished subtasks are read, and so how far back weeks can be opened.</summary>
    public const int DaysBack = 30;

    /// <summary>The weeks before this one that can be opened (WEEKS_BACK in Content/js/jira-schedule.js).</summary>
    public const int WeeksBack = 4;

    private const int MaxEstimateMinutes = 60 * 200;

    private readonly IJiraRequestService _requests;
    private readonly IJiraWorkService _work;
    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly ILogger<JiraScheduleService> _logger;

    public JiraScheduleService(
        IJiraRequestService requests,
        IJiraWorkService work,
        IActivityLogService activityLog,
        IStringLocalizer<SharedResource> localizer,
        ILogger<JiraScheduleService> logger)
    {
        _requests = requests;
        _work = work;
        _activityLog = activityLog;
        _localizer = localizer;
        _logger = logger;
    }

    public static bool IsValid(JiraScheduleSaveRequest? request) =>
        request?.Changes is { Count: > 0 and <= MaxChanges } changes && changes.All(x =>
            x is not null
            && JiraWorkService.IsValidKey(x.Key)
            && (x.SetDueDate || x.EstimateMinutes is not null)
            && IsDateOrEmpty(x.DueDate) && IsDateOrEmpty(x.PreviousDueDate)
            && x.EstimateMinutes is null or (> 0 and <= MaxEstimateMinutes));

    /// <summary>Monday of the first week that can be opened: logs are read from there on.</summary>
    public static DateTime FirstDay(DateTime today) => today.Date.AddDays(-(((int)today.DayOfWeek + 6) % 7) - WeeksBack * 7);

    public async Task<JiraScheduleData> GetAsync(JiraSession session, CancellationToken cancellationToken = default)
    {
        var data = await _requests.GetAsync(session, DaysBack, cancellationToken: cancellationToken);
        var me = await session.Client.GetMyNameAsync(cancellationToken);

        // Parents that can get a new date: open ones with an open subtask of mine, or none of mine yet.
        var mine = data.Subtasks.Where(x => x.StatusCategory != "done").Select(x => x.Parent).Concat(data.Unclaimed).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parents = data.Parents.Where(x => x.StatusCategory != "done" && x.SubtaskCount > 0 && mine.Contains(x.Key)).Select(x => x.Key);
        var found = await Task.WhenAll(parents.Chunk(JiraRequestService.MaxKeys)
            .Select(keys => _work.SearchAsync(session, $"parent in ({string.Join(", ", keys)}) AND statusCategory != Done", null, cancellationToken)));
        return new JiraScheduleData
        {
            Today = data.Today,
            Me = me,
            Subtasks = data.Subtasks,
            Parents = data.Parents,
            Unclaimed = data.Unclaimed,
            Truncated = data.Truncated,
            OthersDue = found.SelectMany(x => x.Issues)
                .Where(x => !string.IsNullOrEmpty(x.DueDate) && !string.Equals(x.AssigneeName, me, StringComparison.OrdinalIgnoreCase))
                .GroupBy(x => x.Parent)
                .ToDictionary(x => x.Key, x => x.Select(y => y.DueDate!).Max(StringComparer.Ordinal)!)
        };
    }

    public async Task<List<JiraScheduleResult>> SaveAsync(JiraSession session, string userId, IReadOnlyList<JiraScheduleChange> changes)
    {
        var results = new List<JiraScheduleResult>();
        foreach (var change in changes)
        {
            results.Add(await SaveOneAsync(session, userId, change));
        }

        return results;
    }

    private async Task<JiraScheduleResult> SaveOneAsync(JiraSession session, string userId, JiraScheduleChange change)
    {
        var key = change.Key!;
        var due = Empty(change.DueDate);
        JiraWorkIssue? before;
        try
        {
            before = await _work.GetRowAsync(session, key);
        }
        catch (Exception ex)
        {
            return Failed(Message(ex));
        }

        if (before is null)
        {
            return Failed(_localizer["Jira.Save.NotFound"].Value);
        }

        if (before.StatusCategory == "done")
        {
            return Conflict(_localizer["JiraSchedule.Save.AlreadyDone", before.Status].Value);
        }

        // Written already (a second try after a lost answer) is fine; any other date is somebody's change.
        if (change.SetDueDate && Empty(before.DueDate) != due && Empty(before.DueDate) != Empty(change.PreviousDueDate))
        {
            return Conflict(_localizer["JiraSchedule.Save.Moved", Describe(before.DueDate)].Value);
        }

        if (change.EstimateMinutes is { } wanted && before.EstimateSeconds is > 0 && before.EstimateSeconds != wanted * 60L)
        {
            return Conflict(_localizer["JiraSchedule.Save.Estimated", ((double)(before.EstimateHours ?? 0)).ToDisplayHours()].Value);
        }

        if (Matches(before))
        {
            return new JiraScheduleResult { Key = key, Outcome = JiraScheduleResult.Saved, Issue = before };
        }

        Exception? unanswered = null;
        try
        {
            await session.Client.UpdatePlanAsync(key, new JiraPlanUpdate(change.SetDueDate, due, change.EstimateMinutes, (int)((before.SpentSeconds ?? 0) / 60)));
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500)
        {
            return Failed(Message(ex), before);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Writing a planned date to Jira was not answered ({Error}); reading the issue instead.", ex.GetType().Name);
            unanswered = ex;
        }

        JiraWorkIssue? after = null;
        try
        {
            after = await _work.GetRowAsync(session, key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not read a planned issue back ({Error}).", ex.GetType().Name);
        }

        if (after is null ? unanswered is not null : !Matches(after))
        {
            return Failed(unanswered is not null ? Message(unanswered) : _localizer["JiraSchedule.Save.NotKept"].Value, after);
        }

        await RecordAsync(userId, change, before);
        return new JiraScheduleResult { Key = key, Outcome = JiraScheduleResult.Saved, Issue = after };

        bool Matches(JiraWorkIssue issue) =>
            (!change.SetDueDate || Empty(issue.DueDate) == due)
            && (change.EstimateMinutes is not { } minutes || issue.EstimateSeconds == minutes * 60L);

        JiraScheduleResult Failed(string message, JiraWorkIssue? issue = null) => new() { Key = key, Outcome = JiraScheduleResult.Failed, Message = message, Issue = issue };
        JiraScheduleResult Conflict(string message) => new() { Key = key, Outcome = JiraScheduleResult.Conflict, Message = message, Issue = before };
    }

    private async Task RecordAsync(string userId, JiraScheduleChange change, JiraWorkIssue before)
    {
        try
        {
            var dates = change.SetDueDate ? _localizer["ActivityLog.JiraDueDateSummary", change.Key!, Describe(before.DueDate), Describe(change.DueDate)].Value : null;
            var estimate = change.EstimateMinutes is { } minutes ? _localizer["ActivityLog.JiraEstimateSummary", change.Key!, (minutes / 60d).ToDisplayHours()].Value : null;
            await _activityLog.LogAsync(userId, ActivityActionType.Update, ActivityEntityType.JiraIssue, change.Key!, string.Join(" · ", new[] { dates, estimate }.Where(x => x is not null)));
        }
        catch (Exception ex)
        {
            // It is in Jira: a missing entry here must not read as a failed write.
            _logger.LogError(ex, "Could not record a planned Jira date.");
        }
    }

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool IsDateOrEmpty(string? value) => string.IsNullOrEmpty(value) || TryDate(value, out _);

    private static bool TryDate(string? value, out DateTime date) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private string Describe(string? iso) => TryDate(iso, out var date) ? date.ToDisplayDate() : _localizer["Jira.Save.NoDueDate"].Value;

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["Jira.Save.Failed"].Value,
        _localizer["Jira.SessionExpired"].Value,
        _localizer["Jira.Save.NotFound"].Value,
        _localizer["Jira.Save.Rejected"].Value,
        withJiraMessages: true,
        forbidden: _localizer["Jira.Forbidden"].Value);
}
