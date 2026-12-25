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

    /// <summary>
    /// What was really logged from a day until today, whatever the due dates say, and how far back
    /// each project still takes a log. keys: one issue per project.
    /// </summary>
    Task<JiraPastLogs> GetPastAsync(JiraSession session, DateTime from, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation: a browser that goes away must not leave a write half done and unrecorded.</summary>
    Task<JiraLogResult> LogAsync(JiraSession session, string userId, JiraLogRequest request);

    /// <summary>
    /// Takes back a log the dialog has just written: only the person's own, only while it is as it
    /// was written, and gone for good. The remaining estimate goes back to what it was before the
    /// log, unless it changed since.
    /// </summary>
    Task<JiraLogResult> DeleteAsync(JiraSession session, string userId, JiraLogDeleteRequest request);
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
        && StartOf(request.Started) is { } start && start.Year >= 2000 && start.Date <= AppClock.Today
        && request.Seconds is >= 60 and <= 86400 && request.Seconds % 60 == 0
        && (request.Comment?.Length ?? 0) <= MaxCommentLength
        && request.Remaining is null or JiraLogRemaining.Auto or JiraLogRemaining.Leave or JiraLogRemaining.Zero
        && request.Known is { Count: <= MaxKnown } known && known.All(x => x is { Length: > 0 and <= 20 } && x.All(char.IsAsciiDigit));

    public static bool IsValid(JiraLogDeleteRequest? request) =>
        request is not null
        && JiraWorkService.IsValidKey(request.Key)
        && request.Id is { Length: > 0 and <= 20 } id && id.All(char.IsAsciiDigit)
        && StartOf(request.Started) is not null
        && request.Before >= 0 && request.After >= 0;

    private static DateTime? StartOf(string? started) =>
        DateTime.TryParseExact(started, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ? start : null;

    public async Task<JiraLogForm> GetFormAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        var times = new ConcurrentDictionary<string, JiraIssueTime>(StringComparer.OrdinalIgnoreCase);
        var readTimes = Parallel.ForEachAsync(
            keys,
            new ParallelOptions { MaxDegreeOfParallelism = ReadsAtOnce, CancellationToken = cancellationToken },
            async (key, ct) => times[key] = await session.Client.GetIssueTimeAsync(key, ct));
        var attributesTask = session.Client.GetLogAttributesAsync(keys[0], cancellationToken);
        var limitTask = DaysBackAsync(session, keys, cancellationToken);
        var commentTask = CommentRequiredAsync(session, cancellationToken);
        await Task.WhenAll(readTimes, attributesTask, limitTask, commentTask);
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
        return new JiraLogForm
        {
            Issues = keys.Select(x => times[x]).ToList(),
            Overtime = OvertimeOf(attributesTask.Result)?.Name,
            DaysBack = limitTask.Result ?? [],
            HoursPerDay = rules.HoursPerDay,
            CommentRequired = attributesTask.Result is not null && commentTask.Result,
            WaitingStatuses = rules.WaitingStatuses.ToList()
        };
    }

    // Null without an answer: then Jira itself decides whether it takes an old day.
    private async Task<Dictionary<string, int>?> DaysBackAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        try
        {
            return await session.Client.GetLogDaysBackAsync(keys, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Could not read WorklogPRO's limits ({Error}).", ex.GetType().Name);
            return null;
        }
    }

    // Without an answer Jira itself decides whether it takes a log without a text.
    private async Task<bool> CommentRequiredAsync(JiraSession session, CancellationToken cancellationToken)
    {
        try
        {
            return await session.Client.IsLogCommentRequiredAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Could not read WorklogPRO's settings ({Error}).", ex.GetType().Name);
            return false;
        }
    }

    public async Task<JiraLogDay> GetDayAsync(JiraSession session, DateTime day, CancellationToken cancellationToken = default)
    {
        var logs = await OwnLogsAsync(session, string.Create(CultureInfo.InvariantCulture, $"worklogDate = \"{day:yyyy-MM-dd}\""), day, day, cancellationToken);
        return new JiraLogDay
        {
            Date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WorkingDay = JiraDashboardMetrics.IsWorkingDay(day),
            Logs = logs
                .Select(x => new JiraLogDayEntry(x.Key, (int)x.Log.Started.TimeOfDay.TotalMinutes, x.Seconds))
                .OrderBy(x => x.Start)
                .ToList()
        };
    }

    public async Task<JiraPastLogs> GetPastAsync(JiraSession session, DateTime from, IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        var today = AppClock.Today;
        var range = string.Create(CultureInfo.InvariantCulture, $"worklogDate >= \"{from:yyyy-MM-dd}\" AND worklogDate <= \"{today:yyyy-MM-dd}\"");
        var logsTask = OwnLogsAsync(session, range, from, today, cancellationToken);
        var limitTask = DaysBackAsync(session, keys, cancellationToken);
        await Task.WhenAll(logsTask, limitTask);
        return new JiraPastLogs
        {
            From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Logs = logsTask.Result
                .GroupBy(x => (Day: JiraDashboardMetrics.WorklogDay(x.Log), x.Key))
                .OrderBy(x => x.Key.Day).ThenBy(x => x.Key.Key, StringComparer.Ordinal)
                .Select(x => new JiraPastLog(x.Key.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), x.Key.Key, x.Sum(y => y.Seconds)))
                .ToList(),
            DaysBack = limitTask.Result?
                .GroupBy(x => x.Key[..x.Key.LastIndexOf('-')], StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Min(y => y.Value))
        };
    }

    /// <summary>The signed-in person's logs of some days, each with the issue it is on.</summary>
    private async Task<List<(string Key, WorklogEntry Log, long Seconds)>> OwnLogsAsync(JiraSession session, string range, DateTime from, DateTime to, CancellationToken cancellationToken)
    {
        var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
        var me = await session.Client.GetMyNameAsync(cancellationToken);
        var issues = await session.Client.SearchIssuesAsync("worklogAuthor = currentUser() AND " + range, includeWorklogs: true, cancellationToken);
        return issues
            .SelectMany(issue => JiraDashboardMetrics.OwnWorklogs(issue.Worklogs, from, to, me).Select(x => (issue.IssueKey, x, (long)(rules.Hours(x) * 3600m))))
            .ToList();
    }

    public Task<JiraLogResult> LogAsync(JiraSession session, string userId, JiraLogRequest request) =>
        AloneAsync(session, request.Key!, () => LogOnceAsync(session, userId, request));

    public Task<JiraLogResult> DeleteAsync(JiraSession session, string userId, JiraLogDeleteRequest request) =>
        AloneAsync(session, request.Key!, () => DeleteOnceAsync(session, userId, request));

    private static async Task<JiraLogResult> AloneAsync(JiraSession session, string key, Func<Task<JiraLogResult>> write)
    {
        var gate = Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(session.BaseUrl + "|" + key) % Gates.Length];
        await gate.WaitAsync();
        try
        {
            return await write();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<JiraLogResult> LogOnceAsync(JiraSession session, string userId, JiraLogRequest request)
    {
        var key = request.Key!;
        var start = StartOf(request.Started)!.Value;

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

        if (attributes is not null && string.IsNullOrWhiteSpace(request.Comment) && await CommentRequiredAsync(session, CancellationToken.None))
        {
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Message = _localizer["JiraRequests.Log.CommentNeeded"].Value };
        }

        if ((AppClock.Today - start.Date).Days is var back and > 0
            && await DaysBackAsync(session, [key], CancellationToken.None) is { } limits && limits.TryGetValue(key, out var allowed) && back > allowed)
        {
            return new JiraLogResult
            {
                Outcome = JiraLogResult.Failed,
                Message = _localizer["JiraRequests.Log.TooOld", allowed, AppClock.Today.AddDays(-allowed).ToString("d", CultureInfo.CurrentCulture)].Value
            };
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
            // Jira answered and refused. Its words go to the log file too: the page can be closed by then.
            _logger.LogWarning(
                "Jira refused a work log on {Issue} ({Api}, {Status}, {Minutes} min from {Start}, text {Text}): {Messages}",
                key, values is null ? "Jira" : "WorklogPRO", (int)ex.StatusCode, request.Seconds / 60, request.Started,
                string.IsNullOrWhiteSpace(request.Comment) ? "empty" : "given", ex.JiraMessages.Count > 0 ? string.Join(" ", ex.JiraMessages) : "no reason given");
            var silent = ex.StatusCode == HttpStatusCode.Forbidden && ex.JiraMessages.Count == 0;
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Message = Message(ex) + (silent ? " " + _localizer["JiraRequests.Log.NoReason"].Value : string.Empty) };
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

    private async Task<JiraLogResult> DeleteOnceAsync(JiraSession session, string userId, JiraLogDeleteRequest request)
    {
        JiraLogResult Result(string outcome, string message, JiraIssueTime? time = null) =>
            new() { Outcome = outcome, Id = request.Id!, Message = message.Length == 0 ? null : _localizer[message].Value, Time = time };

        JiraIssueTime time;
        try
        {
            time = await session.Client.GetIssueTimeAsync(request.Key!);
        }
        catch (Exception ex)
        {
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Id = request.Id!, Message = DeleteMessage(ex) };
        }

        var log = time.Mine.FirstOrDefault(x => x.Id == request.Id);
        if (log is null)
        {
            // Deleted by an earlier try, or in Jira itself.
            return Result(JiraLogResult.Deleted, string.Empty, time);
        }

        if (log.Seconds != request.Seconds || StartMinute(log) != StartOf(request.Started))
        {
            return Result(JiraLogResult.Failed, "JiraRequests.Log.DeleteChanged", time);
        }

        // "auto" would give back the whole time, also what went past the estimate: the exact value from before is better.
        var remaining = request.Before == request.After ? JiraLogRemaining.Leave
            : time.RemainingSeconds == request.After ? (request.Before / 60).ToString(CultureInfo.InvariantCulture) + "m"
            : request.Remaining is null or JiraLogRemaining.Auto ? JiraLogRemaining.Auto : JiraLogRemaining.Leave;
        try
        {
            await session.Client.DeleteWorklogAsync(request.Key!, request.Id!, remaining);
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500 && ex.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.NotFound))
        {
            _logger.LogWarning("Jira refused to delete a work log on {Issue} ({Status}): {Messages}", request.Key, (int)ex.StatusCode, string.Join(" ", ex.JiraMessages));
            return new JiraLogResult { Outcome = JiraLogResult.Failed, Id = request.Id!, Message = DeleteMessage(ex), Time = time };
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Deleting a work log was not answered ({Error}); reading the issue instead.", ex.GetType().Name);
        }

        foreach (var wait in LookAfter)
        {
            await Task.Delay(wait);
            try
            {
                time = await session.Client.GetIssueTimeAsync(request.Key!);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read the issue after deleting a work log ({Error}).", ex.GetType().Name);
                continue;
            }

            if (time.Mine.All(x => x.Id != request.Id))
            {
                await RecordAsync(userId, ActivityActionType.Delete, request.Key + "/" + request.Id, "ActivityLog.JiraTimeDeleted", request.Seconds, request.Key!);
                return Result(JiraLogResult.Deleted, string.Empty, time);
            }
        }

        // Deleting again does no harm: the second one finds nothing.
        return Result(JiraLogResult.Unknown, "JiraRequests.Log.DeleteUnknown");
    }

    private static DateTime StartMinute(JiraOwnLog log) => log.Started.AddTicks(-(log.Started.Ticks % TimeSpan.TicksPerMinute));

    // One entry per change. The change is in Jira: a missing entry must not read as a failure.
    private async Task RecordAsync(string userId, ActivityActionType action, string entity, string text, long seconds, string key)
    {
        try
        {
            if (!await _activityLog.HasAsync(userId, action, ActivityEntityType.JiraIssue, entity))
            {
                var hours = (seconds / 3600m).ToString("0.##", CultureInfo.CurrentCulture);
                await _activityLog.LogAsync(userId, action, ActivityEntityType.JiraIssue, entity, _localizer[text, hours, key].Value);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not record a change of a Jira work log.");
        }
    }

    // A log of this account with this start and length, made after the dialog opened.
    private static JiraOwnLog? Match(JiraIssueTime time, DateTime start, JiraLogRequest request) =>
        time.Mine.FirstOrDefault(x => !request.Known.Contains(x.Id)
            && x.Seconds == request.Seconds
            && StartMinute(x) == start);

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
        var text = request.Overtime ? "ActivityLog.JiraOvertimeLogged" : "ActivityLog.JiraTimeLogged";
        await RecordAsync(userId, ActivityActionType.Create, request.Key + "/" + log.Id, text, request.Seconds, request.Key!);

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

    private string DeleteMessage(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraRequests.Log.DeleteFailed"].Value,
        _localizer["JiraRequests.Log.DeleteDenied"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraRequests.Log.DeleteFailed"].Value,
        withJiraMessages: true,
        forbidden: _localizer["JiraRequests.Log.DeleteForbidden"].Value);

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraRequests.Log.Failed"].Value,
        _localizer["JiraRequests.Log.Denied"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraRequests.Log.Refused"].Value,
        withJiraMessages: true,
        forbidden: _localizer["JiraRequests.Log.Forbidden"].Value);
}
