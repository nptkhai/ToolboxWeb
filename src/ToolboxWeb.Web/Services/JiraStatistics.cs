using System.Globalization;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// The figures of Statistics and the lists behind them, worked out from issues a sync kept: no
/// Jira, no database. A figure is always counted from the rows its list shows (<see cref="Items"/>),
/// so the two cannot differ.
/// </summary>
public sealed class JiraStatistics
{
    /// <summary>The scope that counts progress on every project.</summary>
    public const string AllProjects = "*";

    /// <summary>The project category the team's yearly review is counted on (checked against it on 2026-12-25).</summary>
    public const string ReviewCategory = "EMS.MAINT";

    // Groups of finished work.
    public const string OnTime = "onTime";
    public const string ClosedLate = "closedLate";
    public const string LateWork = "lateWork";
    public const string NoLog = "noLog";
    public const string NoDue = "noDue";

    // Groups of open work.
    public const string Overdue = "overdue";
    public const string OpenNoDue = "openNoDue";
    public const string InTime = "inTime";
    public const string Waiting = "waiting";

    // Groups of work logs.
    public const string SameDay = "sameDay";
    public const string NextDay = "nextDay";
    public const string Later = "later";

    // Groups of quality.
    public const string Reopened = "reopened";
    public const string Returned = "returned";
    public const string Rejected = "rejected";

    // Groups of the estimate.
    public const string EstimateEqual = "equal";
    public const string EstimateOver = "over";
    public const string EstimateUnder = "under";
    public const string EstimateNone = "none";

    /// <summary>The value of a "type" list for hours on issues that are not subtasks.</summary>
    public const string IssueType = "*issue";

    public const decimal OnTimePoints = 9m;
    public const decimal ControlPoints = 6m;
    private const int ReopenDays = 30;

    /// <summary>Open work the review does not count as a backlog: it is with somebody else.</summary>
    private static readonly HashSet<string> NotBacklog = Names("Pending", "Ready to Test", "In Testing", "Ready to Release", "Review US");
    private static readonly HashSet<string> RejectedStatuses = Names("Rejected", "Cancelled");
    private static readonly HashSet<string> CheckStatuses = Names("In Testing", "Review Code", "In Review", "In Verifying");
    private static readonly HashSet<string> WorkStatuses = Names("To Do", "Open", "Reopened", "In Analysis", "Ready to Develop", "In Developing", "In Progress", "IN BE", "IN FE");

    private readonly IReadOnlyList<JiraStatIssue> _issues;
    private readonly IReadOnlyList<JiraStatIssue> _counted;
    private readonly JiraPeriod _period;
    private readonly JiraPeriod? _before;
    private readonly JiraRules _rules;
    private readonly DateTime _today;

    /// <param name="issues">Everything the syncs of these years kept, each issue once.</param>
    /// <param name="before">The period to compare with; null when its year was not synced.</param>
    /// <param name="scope">A project category, or <see cref="AllProjects"/>. Hours always count every project.</param>
    public JiraStatistics(IReadOnlyList<JiraStatIssue> issues, JiraPeriod period, JiraPeriod? before, string scope, JiraRules rules, DateTime today)
    {
        _issues = issues;
        _counted = issues
            .Where(IsCounted)
            .Where(x => scope == AllProjects || string.Equals(x.Category, scope, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _period = period;
        _before = before;
        _rules = rules;
        _today = today.Date;
    }

    /// <summary>The project categories of the person's own work, most issues first.</summary>
    public static IReadOnlyList<string> Scopes(IEnumerable<JiraStatIssue> issues) => issues
        .Where(x => IsCounted(x) && x.Category.Length > 0)
        .GroupBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count())
        .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => g.Key)
        .ToList();

    /// <summary>The scope asked for when these issues have it; else the review's category, else every project.</summary>
    public static string PickScope(string? asked, IReadOnlyList<string> scopes)
    {
        if (asked == AllProjects)
        {
            return AllProjects;
        }

        return scopes.FirstOrDefault(x => string.Equals(x, asked?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? scopes.FirstOrDefault(x => string.Equals(x, ReviewCategory, StringComparison.OrdinalIgnoreCase))
            ?? AllProjects;
    }

    public JiraStatisticsFigures Figures()
    {
        var types = Types();
        return new JiraStatisticsFigures
        {
            Logs = Logs(),
            Hours = Hours(),
            OnTime = OnTimeFigure(),
            Volume = new JiraStatVolume(
                DoneRows(_period).Count,
                ReceivedRows(_period).Count,
                _before is null ? null : DoneRows(_before).Count,
                _before is null ? null : ReceivedRows(_before).Count),
            Backlog = Backlog(),
            Quality = Quality(),
            Progress = Progress(),
            Estimates = Estimates(),
            UntypedCount = types.FirstOrDefault(x => x is { Issue: false, Type.Length: 0 })?.Count ?? 0,
            BarUnit = _period.Type == "year" ? "month" : "day",
            Bars = Bars(),
            Types = types
        };
    }

    /// <summary>The rows behind a figure; null for a name that is none of them.</summary>
    public JiraStatItems? Items(string? metric, string? value) => metric switch
    {
        "logs" => List("log", [NextDay, Later, SameDay], LogRows(_period)),
        "bar" => List("log", [NextDay, Later, SameDay], BarRows(value)),
        "hours" => List("issue", [], WorkedRows(_period)),
        "type" => List("issue", [], WorkedRows(_period).Where(x => TypeKey(x.Issue) == (value ?? string.Empty)).ToList()),
        "onTime" => List("issue", [ClosedLate, LateWork, NoLog, NoDue, OnTime], ClosedRows(_period)),
        "done" => List("issue", [], DoneRows(_period)),
        "received" => List("issue", [], ReceivedRows(_period)),
        "open" => List("issue", [Overdue, OpenNoDue, InTime, Waiting], OpenRows(_counted)),
        "quality" => List("issue", [Reopened, Returned, Rejected], QualityRows()),
        "reviewDone" => List("issue", [ClosedLate, LateWork, NoLog, NoDue, OnTime], ReviewClosedRows()),
        "reviewOpen" => List("issue", [OpenNoDue, Overdue, InTime], ReviewOpenRows()),
        "estimate" => List("issue", [EstimateNone, EstimateUnder, EstimateOver, EstimateEqual], EstimateRows()),
        "shortDays" => List("day", [], DayRows(x => x > 0 && x < _rules.HoursPerDay)),
        "emptyDays" => List("day", [], DayRows(x => x == 0)),
        _ => null
    };

    // ------------------------------------------------------------------ work logs

    private sealed record Row(JiraStatIssue Issue, JiraStatItem Item);

    /// <summary>
    /// When a log was written: on the day of the work, by the next working day (Friday's work on
    /// Saturday, Sunday or Monday counts here), or later. Anything after the day itself is late.
    /// </summary>
    public static string LogGroup(JiraStatLog log)
    {
        if (log.Created.Date <= log.Started.Date)
        {
            return SameDay;
        }

        var workingDays = 0;
        for (var day = log.Started.Date.AddDays(1); day <= log.Created.Date && workingDays < 2; day = day.AddDays(1))
        {
            workingDays += JiraDashboardMetrics.IsWorkingDay(day) ? 1 : 0;
        }

        return workingDays < 2 ? NextDay : Later;
    }

    private List<Row> LogRows(JiraPeriod period) => _issues
        .SelectMany(issue => issue.Logs.Where(x => period.Contains(x.Started)).Select(log => new Row(issue, new JiraStatItem
        {
            Group = LogGroup(log),
            Key = issue.Key,
            Summary = issue.Summary,
            Type = issue.SubTaskType,
            Hours = log.Seconds / 3600m,
            Day = log.Started.Date,
            WrittenAt = log.Created,
            DaysLate = Math.Max(0, (log.Created.Date - log.Started.Date).Days)
        })))
        .OrderByDescending(x => x.Item.DaysLate)
        .ThenByDescending(x => x.Item.Day)
        .ToList();

    private JiraStatLogs Logs()
    {
        var rows = LogRows(_period);
        return new JiraStatLogs(
            rows.Count,
            Count(rows, SameDay),
            Count(rows, NextDay),
            Count(rows, Later),
            LatePercent(rows),
            _before is null ? null : LatePercent(LogRows(_before)));

        static decimal? LatePercent(List<Row> rows) => Percent(rows.Count - Count(rows, SameDay), rows.Count);
    }

    private Dictionary<DateTime, decimal> HoursByDay(JiraPeriod period) => _issues
        .SelectMany(x => x.Logs)
        .Where(x => period.Contains(x.Started))
        .GroupBy(x => x.Started.Date)
        .ToDictionary(g => g.Key, g => g.Sum(x => x.Seconds) / 3600m);

    private JiraStatHours Hours() => new(
        HoursByDay(_period).Values.Sum(),
        WorkingDays(_period.Start, _period.End < _today ? _period.End : _today).Count() * _rules.HoursPerDay,
        DayRows(x => x > 0 && x < _rules.HoursPerDay).Count,
        DayRows(x => x == 0).Count,
        _before is null ? null : HoursByDay(_before).Values.Sum());

    // Today is left out: it is not over yet.
    private List<Row> DayRows(Func<decimal, bool> wanted)
    {
        var hours = HoursByDay(_period);
        return WorkingDays(_period.Start, _period.End < _today ? _period.End : _today.AddDays(-1))
            .Where(day => wanted(hours.GetValueOrDefault(day)))
            .OrderByDescending(day => day)
            .Select(day => new Row(new JiraStatIssue(), new JiraStatItem { Day = day, Hours = hours.GetValueOrDefault(day), EstimateHours = _rules.HoursPerDay }))
            .ToList();
    }

    private static IEnumerable<DateTime> WorkingDays(DateTime from, DateTime to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (JiraDashboardMetrics.IsWorkingDay(day))
            {
                yield return day;
            }
        }
    }

    // ------------------------------------------------------------------ chart

    private List<JiraStatBar> Bars()
    {
        var logs = LogRows(_period);
        if (_period.Type == "year")
        {
            return Enumerable.Range(0, 12).Select(i => _period.Start.AddMonths(i)).Select(month =>
            {
                var end = month.AddMonths(1).AddDays(-1);
                return Bar(MonthKey(month), logs.Where(x => x.Item.Day!.Value.Month == month.Month).ToList(),
                    WorkingDays(month, end).Count() * _rules.HoursPerDay, _today >= month && _today <= end, month > _today);
            }).ToList();
        }

        return Enumerable.Range(0, (_period.End - _period.Start).Days + 1).Select(i => _period.Start.AddDays(i)).Select(day =>
            Bar(DayKey(day), logs.Where(x => x.Item.Day == day).ToList(),
                JiraDashboardMetrics.IsWorkingDay(day) ? _rules.HoursPerDay : 0m, day == _today, day > _today)).ToList();

        static JiraStatBar Bar(string key, List<Row> rows, decimal target, bool isToday, bool isFuture)
        {
            decimal Sum(string group) => rows.Where(x => x.Item.Group == group).Sum(x => x.Item.Hours);
            return new JiraStatBar(key, Sum(SameDay), Sum(NextDay), Sum(Later), target, isToday, isFuture);
        }
    }

    private List<Row> BarRows(string? key) => LogRows(_period)
        .Where(x => (_period.Type == "year" ? MonthKey(x.Item.Day!.Value) : DayKey(x.Item.Day!.Value)) == key)
        .ToList();

    private static string DayKey(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string MonthKey(DateTime day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ hours by kind of work

    private static string TypeKey(JiraStatIssue issue) => issue.Subtask ? issue.SubTaskType : IssueType;

    // Issues with the person's hours in the period, and those hours.
    private List<Row> WorkedRows(JiraPeriod period) => _issues
        .Select(issue => (Issue: issue, Seconds: issue.Logs.Where(x => period.Contains(x.Started)).Sum(x => x.Seconds)))
        .Where(x => x.Seconds > 0)
        .Select(x => new Row(x.Issue, Describe(x.Issue, string.Empty, 0, x.Seconds)))
        .OrderByDescending(x => x.Item.Hours)
        .ThenBy(x => x.Item.Key, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private List<JiraStatType> Types()
    {
        var before = _before is null
            ? null
            : WorkedRows(_before).GroupBy(x => TypeKey(x.Issue), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Item.Hours), StringComparer.OrdinalIgnoreCase);
        return WorkedRows(_period)
            .GroupBy(x => TypeKey(x.Issue))
            .Select(g => new JiraStatType(
                g.Key == IssueType ? string.Empty : g.Key,
                g.Key == IssueType,
                g.Sum(x => x.Item.Hours),
                g.Count(),
                before is null ? null : before.GetValueOrDefault(g.Key)))
            .OrderBy(x => x.Type.Length == 0)
            .ThenBy(x => x.Issue)
            .ThenByDescending(x => x.Hours)
            .ToList();
    }

    // ------------------------------------------------------------------ finished work

    // A person's work is their subtasks, and their stories nobody split into subtasks (a sync
    // leaves the other stories out).
    private static bool IsCounted(JiraStatIssue issue) =>
        issue.Mine && !issue.Split && (issue.Subtask || string.Equals(issue.Type.Trim(), "Story", StringComparison.OrdinalIgnoreCase));

    private static bool IsDone(JiraStatIssue issue) => JiraStatus.IsDone(issue.Status, issue.StatusCategory);

    /// <summary>
    /// When finished work reached the status it is in now. Read from its status changes: Jira's own
    /// resolution date is empty on nearly every subtask here. Null while it is open, or without a change.
    /// </summary>
    public static DateTime? DoneAt(JiraStatIssue issue)
    {
        if (!IsDone(issue))
        {
            return null;
        }

        return (issue.Moves.LastOrDefault(x => string.Equals(x.To, issue.Status, StringComparison.OrdinalIgnoreCase))
            ?? issue.Moves.LastOrDefault(x => x.ToDone))?.At;
    }

    private static DateTime? LastWork(JiraStatIssue issue) => issue.Logs.Count == 0 ? null : issue.Logs.Max(x => x.Started).Date;

    /// <summary>Why finished work is on time or not.</summary>
    public static string ClosedGroup(JiraStatIssue issue)
    {
        if (issue.Due is not { } due)
        {
            return NoDue;
        }

        if (DoneAt(issue)!.Value.Date <= due.Date)
        {
            return OnTime;
        }

        return LastWork(issue) switch
        {
            null => NoLog,
            { } last when last <= due.Date => ClosedLate,
            _ => LateWork
        };
    }

    private static JiraStatItem Describe(JiraStatIssue issue, string group, int daysLate, long? seconds = null) => new()
    {
        Group = group,
        Key = issue.Key,
        Summary = issue.Summary,
        Type = issue.Subtask ? issue.SubTaskType : issue.Type.Trim(),
        Status = issue.Status,
        StatusTone = JiraStatus.Tone(issue.Status, issue.StatusCategory),
        Due = issue.Due,
        LastWork = LastWork(issue),
        Done = DoneAt(issue),
        EstimateHours = issue.EstimateSeconds / 3600m,
        Hours = (seconds ?? issue.SpentSeconds) / 3600m,
        DaysLate = daysLate
    };

    private static List<Row> Closed(IEnumerable<JiraStatIssue> issues) => issues
        .Where(x => DoneAt(x) is not null && !RejectedStatuses.Contains(x.Status.Trim()))
        .Select(x => new Row(x, Describe(x, ClosedGroup(x), x.Due is { } due ? Math.Max(0, (DoneAt(x)!.Value.Date - due.Date).Days) : 0)))
        .OrderByDescending(x => x.Item.DaysLate)
        .ThenByDescending(x => x.Item.Done)
        .ToList();

    private List<Row> ClosedRows(JiraPeriod period) => Closed(_counted.Where(x => DoneAt(x) is { } at && period.Contains(at)));

    private List<Row> DoneRows(JiraPeriod period) => _counted
        .Where(x => DoneAt(x) is { } at && period.Contains(at))
        .Select(x => new Row(x, Describe(x, string.Empty, 0)))
        .OrderByDescending(x => x.Item.Done)
        .ToList();

    private List<Row> ReceivedRows(JiraPeriod period) => _counted
        .Where(x => period.Contains(x.Created))
        .OrderByDescending(x => x.Created)
        .Select(x => new Row(x, Describe(x, string.Empty, 0)))
        .ToList();

    private JiraStatOnTime OnTimeFigure()
    {
        var rows = ClosedRows(_period);
        var onTime = Count(rows, OnTime);
        var byWork = onTime + Count(rows, ClosedLate);
        var before = _before is null ? null : ClosedRows(_before);
        return new JiraStatOnTime(rows.Count, onTime, byWork, Percent(onTime, rows.Count), Percent(byWork, rows.Count),
            before is null ? null : Percent(Count(before, OnTime), before.Count));
    }

    // ------------------------------------------------------------------ open work

    private bool IsWaiting(JiraStatIssue issue) => NotBacklog.Contains(issue.Status.Trim()) || _rules.IsWaiting(issue.Status);

    private string OpenGroup(JiraStatIssue issue) =>
        IsWaiting(issue) ? Waiting
        : issue.Due is not { } due ? OpenNoDue
        : due.Date < _today ? Overdue
        : InTime;

    private List<Row> OpenRows(IEnumerable<JiraStatIssue> issues) => issues
        .Where(x => !IsDone(x))
        .Select(x => new Row(x, Describe(x, OpenGroup(x), OpenGroup(x) == Overdue ? (_today - x.Due!.Value.Date).Days : 0)))
        .OrderByDescending(x => x.Item.DaysLate)
        .ThenBy(x => x.Item.Due ?? DateTime.MaxValue)
        .ThenBy(x => x.Item.Key, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private JiraStatBacklog Backlog()
    {
        var rows = OpenRows(_counted);
        var waiting = Count(rows, Waiting);
        return new JiraStatBacklog(rows.Count - waiting, Count(rows, Overdue), Count(rows, OpenNoDue), waiting);
    }

    // ------------------------------------------------------------------ quality

    // One row per issue and kind: an issue can be both reopened and returned.
    private List<Row> QualityRows()
    {
        var rows = new List<Row>();
        foreach (var issue in _counted)
        {
            if (ReopenedIn(issue, _period))
            {
                rows.Add(new Row(issue, Describe(issue, Reopened, 0)));
            }

            if (issue.Moves.Any(x => _period.Contains(x.At) && CheckStatuses.Contains(x.From.Trim()) && WorkStatuses.Contains(x.To.Trim())))
            {
                rows.Add(new Row(issue, Describe(issue, Returned, 0)));
            }

            if (RejectedStatuses.Contains(issue.Status.Trim()) && DoneAt(issue) is { } at && _period.Contains(at))
            {
                rows.Add(new Row(issue, Describe(issue, Rejected, 0)));
            }
        }

        return rows;
    }

    // Opened again within 30 days of being finished. Taking back a rejection is not that: people pick
    // Rejected by mistake and undo it in the same minute.
    private static bool ReopenedIn(JiraStatIssue issue, JiraPeriod period)
    {
        DateTime? done = null;
        foreach (var move in issue.Moves)
        {
            if (move is { FromDone: true, ToDone: false } && !RejectedStatuses.Contains(move.From.Trim()) && period.Contains(move.At)
                && (done is null || (move.At - done.Value).TotalDays <= ReopenDays))
            {
                return true;
            }

            if (move.ToDone)
            {
                done = move.At;
            }
        }

        return false;
    }

    private JiraStatQuality Quality()
    {
        var rows = QualityRows();
        return new JiraStatQuality(Count(rows, Reopened), Count(rows, Returned), Count(rows, Rejected));
    }

    // ------------------------------------------------------------------ the yearly review

    private IEnumerable<JiraStatIssue> ReviewIssues() => _counted.Where(x => x.Created.Year == _period.Start.Year);

    private List<Row> ReviewClosedRows() => Closed(ReviewIssues());

    private List<Row> ReviewOpenRows() => OpenRows(ReviewIssues()).Where(x => x.Item.Group != Waiting).ToList();

    /// <summary>Points for keeping late open work down, by its share of the open work.</summary>
    public static decimal ControlScore(int late, int open)
    {
        if (late <= 0 || open <= 0)
        {
            return ControlPoints;
        }

        var share = late * 100m / open;
        return share switch
        {
            <= 10m => 4.8m,
            <= 20m => 3.6m,
            <= 30m => 2.4m,
            <= 50m => 1.2m,
            _ => 0m
        };
    }

    /// <summary>Points for finishing on time.</summary>
    public static decimal OnTimeScore(int onTime, int total) => total > 0 ? OnTimePoints * onTime / total : OnTimePoints;

    private JiraStatProgress Progress()
    {
        var closed = ReviewClosedRows();
        var open = ReviewOpenRows();
        var onTime = Count(closed, OnTime);
        var noDue = Count(open, OpenNoDue);
        var late = noDue + Count(open, Overdue);
        var control = ControlScore(late, open.Count);
        var step = Enumerable.Range(0, late + 1).FirstOrDefault(n => ControlScore(late - n, open.Count) > control);
        var losses = new[] { ClosedLate, LateWork, NoLog, NoDue }
            .Select(cause => new JiraStatLoss(cause, Count(closed, cause), OnTimePoints - OnTimeScore(closed.Count - Count(closed, cause), closed.Count)))
            .Append(new JiraStatLoss("open", late, ControlPoints - control))
            .Where(x => x.Count > 0)
            .OrderByDescending(x => x.Points)
            .ToList();
        var onTimeScore = OnTimeScore(onTime, closed.Count);
        return new JiraStatProgress
        {
            Year = _period.Start.Year,
            Score = onTimeScore + control,
            OnTimeScore = onTimeScore,
            ControlScore = control,
            Done = closed.Count,
            OnTime = onTime,
            Open = open.Count,
            OpenLate = late,
            OpenNoDue = noDue,
            ControlScoreWithDueDates = ControlScore(late - noDue, open.Count),
            ToNextStep = step,
            NextStepScore = ControlScore(late - step, open.Count),
            OnTimeScoreIfClosedThen = OnTimeScore(onTime + Count(closed, ClosedLate), closed.Count),
            Losses = losses
        };
    }

    // ------------------------------------------------------------------ estimates

    /// <summary>How the hours logged compare with the estimate; one percent either way is equal.</summary>
    public static string EstimateGroup(JiraStatIssue issue)
    {
        if (issue.EstimateSeconds <= 0)
        {
            return EstimateNone;
        }

        var gap = issue.SpentSeconds - issue.EstimateSeconds;
        return Math.Abs(gap) * 100 <= issue.EstimateSeconds ? EstimateEqual : gap > 0 ? EstimateOver : EstimateUnder;
    }

    // Finished subtasks of every project, the widest gap first.
    private List<Row> EstimateRows() => _issues
        .Where(x => x.Mine && x.Subtask && DoneAt(x) is { } at && _period.Contains(at) && !RejectedStatuses.Contains(x.Status.Trim()))
        .OrderByDescending(x => Math.Abs(x.SpentSeconds - x.EstimateSeconds))
        .Select(x => new Row(x, Describe(x, EstimateGroup(x), 0)))
        .ToList();

    private JiraStatEstimates Estimates()
    {
        var rows = EstimateRows();
        decimal Gap(string group) => rows.Where(x => x.Item.Group == group).Sum(x => Math.Abs(x.Item.Hours - x.Item.EstimateHours));
        var days = rows.Select(x => (decimal)Math.Max(0, (DoneAt(x.Issue)!.Value.Date - x.Issue.Created.Date).Days)).Order().ToList();
        return new JiraStatEstimates(
            rows.Count,
            Count(rows, EstimateEqual),
            Count(rows, EstimateUnder),
            Count(rows, EstimateOver),
            Count(rows, EstimateNone),
            Gap(EstimateUnder),
            Gap(EstimateOver),
            days.Count == 0 ? null : (days[(days.Count - 1) / 2] + days[days.Count / 2]) / 2m);
    }

    // ------------------------------------------------------------------ helpers

    private static int Count(List<Row> rows, string group) => rows.Count(x => x.Item.Group == group);

    private static decimal? Percent(int part, int total) => total > 0 ? part * 100m / total : null;

    private static JiraStatItems List(string kind, IReadOnlyList<string> groups, List<Row> rows) =>
        new(kind, groups.Where(g => rows.Any(x => x.Item.Group == g)).ToList(), rows.Select(x => x.Item).ToList());

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
}
