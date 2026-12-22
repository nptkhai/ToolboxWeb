using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Logs time from the Requests screen, one log per call, through the WorklogPRO add-on when Jira
/// has it (its "Over Time?" box cannot be filled any other way), else through Jira's own API.
/// Never trusts the answer alone: every log is read back from the issue, and its overtime box from
/// the add-on. Never writes the same one twice: before writing, and whenever the answer is lost, it
/// looks for a log of this account with the same start and length that was not there when the
/// dialog opened (the same pattern as <see cref="JiraSubtaskService"/>).
/// </summary>
public interface IJiraWorklogService
{
    Task<JiraLogForm> GetFormAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);

    Task<JiraLogDay> GetDayAsync(JiraSession session, DateTime day, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation: a browser that goes away must not leave a write half done and unrecorded.</summary>
    Task<JiraLogResult> LogAsync(JiraSession session, string userId, JiraLogRequest request);
}

public sealed partial class JiraWorklogService : IJiraWorklogService
{
    /// <summary>The most issues one dialog logs on (one call each).</summary>
    public const int MaxIssues = 20;

    /// <summary>Jira's default limit of a text field.</summary>
    public const int MaxCommentLength = 32767;

    private const int MaxKnown = 2000;
    private const int ReadsAtOnce = 4;

    // How long to wait before each look for a log that should be there.
    private static readonly TimeSpan[] LookAfter = [TimeSpan.Zero, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)];

    // One log at a time per issue: a second click or window waits, then finds what the first one made.
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly IJiraCatalogService _catalogs;
    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly ILogger<JiraWorklogService> _logger;

    public JiraWorklogService(
        IJiraCatalogService catalogs,
        IActivityLogService activityLog,
        IStringLocalizer<SharedResource> localizer,
        ILogger<JiraWorklogService> logger)
    {
        _catalogs = catalogs;
        _activityLog = activityLog;
        _localizer = localizer;
        _logger = logger;
    }

    [GeneratedRegex(@"over\s*-?\s*time|\bOT\b", RegexOptions.IgnoreCase)]
    private static partial Regex OvertimeName();

    /// <summary>A well-formed key, whole minutes up to a day, a start that is not after today, text within Jira's length.</summary>
    public static bool IsValid(JiraLogRequest? request) =>
        request is not null
        && JiraWorkService.IsValidKey(request.Key)
        && StartOf(request) is { } start && start.Year >= 2000 && start.Date <= AppClock.Today
        && request.Seconds is >= 60 and <= 86400 && request.Seconds % 60 == 0
        && (request.Comment?.Length ?? 0) <= MaxCommentLength
        && request.Remaining is null or JiraLogRemaining.Auto or JiraLogRemaining.Leave or JiraLogRemaining.Zero
        && request.Known is { Count: <= MaxKnown } known && known.All(x => x is { Length: > 0 and <= 20 } && x.All(char.IsAsciiDigit));

    private static DateTime? StartOf(JiraLogRequest request) =>
        DateTime.TryParseExact(request.Started, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ? start : null;

    public async Task<JiraLogForm> GetFormAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        var times = new ConcurrentDictionary<string, JiraIssueTime>(StringComparer.OrdinalIgnoreCase);
        var readTimes = Parallel.ForEachAsync(
            keys,
            new ParallelOptions { MaxDegreeOfParallelism = ReadsAtOnce, CancellationToken = cancellationToken },
            async (key, ct) => times[key] = await session.Client.GetIssueTimeAsync(key, ct));
        var attributesTask = session.Client.GetLogAttributesAsync(keys[0], cancellationToken);
        var limitTask = DaysBackAsync(session, cancellationToken);
        await Task.WhenAll(readTimes, attributesTask, limitTask);
        return new JiraLogForm
        {
            Issues = keys.Select(x => times[x]).ToList(),
            Overtime = OvertimeOf(attributesTask.Result)?.Name,
            DaysBack = limitTask.Result,
            HoursPerDay = (await _catalogs.GetRulesAsync(session.BaseUrl)).HoursPerDay
        };
    }

    // Only for a warning: the dialog works without it.
    private async Task<int?> DaysBackAsync(JiraSession session, CancellationToken cancellationToken)
    {
        try
        {
            return await session.Client.GetLogDaysBackAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Could not read WorklogPRO's limits ({Error}).", ex.GetType().Name);
            return null;
        }
    }

    public async Task<JiraLogDay> GetDayAsync(JiraSession session, DateTime day, CancellationToken cancellationToken = default)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
        var me = await session.Client.GetMyNameAsync(cancellationToken);
        var issues = await session.Client.SearchIssuesAsync(
            string.Create(CultureInfo.InvariantCulture, $"worklogAuthor = currentUser() AND worklogDate = \"{day:yyyy-MM-dd}\""),
            includeWorklogs: true,
            cancellationToken);
        return new JiraLogDay
        {
            Date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WorkingDay = JiraDashboardMetrics.IsWorkingDay(day),
            Logs = issues
                .SelectMany(issue => JiraDashboardMetrics.OwnWorklogs(issue.Worklogs, day, day, me)
                    .Select(x => new JiraLogDayEntry(issue.IssueKey, (int)x.Started.TimeOfDay.TotalMinutes, (long)(rules.Hours(x) * 3600m))))
                .OrderBy(x => x.Start)
                .ToList()
        };
    }

    public async Task<JiraLogResult> LogAsync(JiraSession session, string userId, JiraLogRequest request)
    {
        var gate = Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(session.BaseUrl + "|" + request.Key) % Gates.Length];
        await gate.WaitAsync();
        try
        {
            return await LogOnceAsync(session, userId, request);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<JiraLogResult> LogOnceAsync(JiraSession session, string userId, JiraLogRequest request)
    {
        var key = request.Key!;
        var start = StartOf(request)!.Value;

        // Nothing is sent before Jira has said what is there: a failed read here writes nothing.
        JiraIssueTime time;
        List<JiraLogAttribute>? attributes;
        try
        {
            time = await session.Client.GetIssueTimeAsync(key);
            attributes = await session.Client.GetLogAttributesAsync(key);
        }
        catch (Exception ex)
        {
            return request.CheckOnly
                ? new JiraLogResult { Outcome = JiraLogResult.Unknown, Message = _localizer["JiraRequests.Log.UnknownUnread"].Value }
                : new JiraLogResult { Outcome = JiraLogResult.Failed, Message = Message(ex) };
        }

        var overtime = OvertimeOf(attributes);
        if (Match(time, start, request) is { } earlier)
        {
            return await FinishAsync(session, userId, request, earlier, time, overtime, JiraLogResult.Found);
        }

        if (request.CheckOnly)
        {
            return new JiraLogResult { Outcome = JiraLogResult.Missing, Message = _localizer["JiraRequests.Log.Missing"].Value, Time = time };
        }

        if (request.Overtime && overtime is null)
        {
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Message = _localizer["JiraRequests.Log.NoOvertime"].Value };
        }

        var values = attributes?.Where(x => x != overtime && x.DefaultValue.Length > 0).ToDictionary(x => x.Id, x => x.DefaultValue);
        var asked = attributes?.Where(x => x != overtime && x.Required && x.DefaultValue.Length == 0).Select(x => x.Name).ToList() ?? [];
        if (asked.Count > 0)
        {
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Message = _localizer["JiraRequests.Log.OtherRequired", string.Join(", ", asked)].Value };
        }

        if (overtime is not null)
        {
            values![overtime.Id] = OvertimeValue(overtime, request.Overtime);
        }

        var answered = true;
        try
        {
            await session.Client.AddWorklogAsync(new JiraNewLog
            {
                IssueKey = key,
                Started = start,
                Seconds = request.Seconds,
                Comment = request.Comment?.Trim() ?? string.Empty,
                Remaining = request.Remaining ?? JiraLogRemaining.Auto,
                Attributes = values
            });
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500 && ex.StatusCode != HttpStatusCode.RequestTimeout)
        {
            // Jira answered and refused.
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Message = Message(ex) };
        }
        catch (Exception ex)
        {
            // No answer, or one that says nothing: the log may exist.
            _logger.LogWarning("Logging time in Jira was not answered ({Error}); reading the issue instead.", ex.GetType().Name);
            answered = false;
        }

        // Also after a good answer: WorklogPRO is known to answer 200 without having written the log.
        var (looked, found, after) = await LookAsync(session, key, start, request);
        return found is not null
            ? await FinishAsync(session, userId, request, found, after!, overtime, JiraLogResult.Created)
            : new JiraLogResult
            {
                Outcome = JiraLogResult.Unknown,
                Message = _localizer[!looked ? "JiraRequests.Log.UnknownUnread" : answered ? "JiraRequests.Log.UnknownAnswered" : "JiraRequests.Log.UnknownNotYet"].Value
            };
    }

    private async Task<(bool Looked, JiraOwnLog? Log, JiraIssueTime? Time)> LookAsync(JiraSession session, string key, DateTime start, JiraLogRequest request)
    {
        var looked = false;
        foreach (var wait in LookAfter)
        {
            await Task.Delay(wait);
            try
            {
                var time = await session.Client.GetIssueTimeAsync(key);
                looked = true;
                if (Match(time, start, request) is { } log)
                {
                    return (true, log, time);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read the issue after logging time ({Error}).", ex.GetType().Name);
            }
        }

        return (looked, null, null);
    }

    // A log of this account with this start and length, made after the dialog opened.
    private static JiraOwnLog? Match(JiraIssueTime time, DateTime start, JiraLogRequest request) =>
        time.Mine.FirstOrDefault(x => !request.Known.Contains(x.Id)
            && x.Seconds == request.Seconds
            && x.Started.AddTicks(-(x.Started.Ticks % TimeSpan.TicksPerMinute)) == start);

    private static JiraLogAttribute? OvertimeOf(List<JiraLogAttribute>? attributes) =>
        attributes?.FirstOrDefault(x => string.Equals(x.Type, "BOOL", StringComparison.OrdinalIgnoreCase) && OvertimeName().IsMatch(x.Name));

    // The add-on keeps a yes/no box as text; its default tells which pair of words it uses.
    private static string OvertimeValue(JiraLogAttribute attribute, bool on) =>
        attribute.DefaultValue.Trim().ToLowerInvariant() is "true" or "false" ? (on ? "true" : "false") : on ? "yes" : "no";

    private static bool IsOn(string? value) => value?.Trim().ToLowerInvariant() is "yes" or "true" or "on" or "1";

    // It is in Jira: record it once and read its overtime box back.
    private async Task<JiraLogResult> FinishAsync(
        JiraSession session, string userId, JiraLogRequest request, JiraOwnLog log, JiraIssueTime time, JiraLogAttribute? overtime, string outcome)
    {
        try
        {
            var entity = request.Key + "/" + log.Id;
            if (!await _activityLog.HasAsync(userId, ActivityActionType.Create, ActivityEntityType.JiraIssue, entity))
            {
                var hours = (request.Seconds / 3600m).ToString("0.##", CultureInfo.CurrentCulture);
                await _activityLog.LogAsync(
                    userId,
                    ActivityActionType.Create,
                    ActivityEntityType.JiraIssue,
                    entity,
                    _localizer[request.Overtime ? "ActivityLog.JiraOvertimeLogged" : "ActivityLog.JiraTimeLogged", hours, request.Key!].Value);
            }
        }
        catch (Exception ex)
        {
            // It is in Jira: a missing entry here must not read as a failed log.
            _logger.LogError(ex, "Could not record a Jira work log.");
        }

        string? warning = null;
        if (overtime is not null)
        {
            try
            {
                var values = await session.Client.GetLogAttributeValuesAsync(log.Id);
                if (IsOn(values.GetValueOrDefault(overtime.Id)) != request.Overtime)
                {
                    warning = _localizer[request.Overtime ? "JiraRequests.Log.OvertimeNotSet" : "JiraRequests.Log.OvertimeSet", overtime.Name].Value;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read a work log's overtime box back ({Error}).", ex.GetType().Name);
                warning = _localizer["JiraRequests.Log.OvertimeUnread", overtime.Name].Value;
            }
        }

        return new JiraLogResult { Outcome = outcome, Id = log.Id, Warning = warning, Time = time };
    }

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraRequests.Log.Failed"].Value,
        _localizer["JiraRequests.Log.Denied"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraRequests.Log.Refused"].Value,
        withJiraMessages: true);
}
