namespace ToolboxWeb.Web.ViewModels.Jira;

// Statistics (/statistics.html). What a sync keeps of each issue (JiraStat*), and what the page
// shows of it (JiraStatistics*). Raw values only: the page formats them in the UI culture.

/// <summary>One issue as a sync keeps it (Services/JiraStatisticsService.cs). Times are in the app time zone, without a kind.</summary>
public sealed class JiraStatIssue
{
    public string Key { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string Project { get; init; } = string.Empty;

    /// <summary>Jira's project category (EMS.MAINT…); empty when the project has none.</summary>
    public string Category { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public bool Subtask { get; init; }

    /// <summary>The "Sub-task Type" field (Developing, Meeting…).</summary>
    public string SubTaskType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;

    /// <summary>Jira's status category: "new", "indeterminate" or "done".</summary>
    public string StatusCategory { get; init; } = string.Empty;

    /// <summary>Assigned to the person whose statistics these are.</summary>
    public bool Mine { get; init; }

    /// <summary>A story that has subtasks: they are counted, not the story. Known from the list of a sync, not from the issue.</summary>
    public bool Split { get; set; }
    public DateTime Created { get; init; }
    public DateTime? Due { get; init; }
    public long EstimateSeconds { get; init; }

    /// <summary>Every hour logged on the issue, by anyone: what the estimate is compared with.</summary>
    public long SpentSeconds { get; init; }

    /// <summary>Jira's "updated" as it writes it: another text means the issue has to be read again.</summary>
    public string Updated { get; init; } = string.Empty;

    /// <summary>The person's own work logs.</summary>
    public List<JiraStatLog> Logs { get; set; } = [];

    /// <summary>Status changes, oldest first.</summary>
    public List<JiraStatMove> Moves { get; init; } = [];
}

/// <param name="Started">When the work was done.</param>
/// <param name="Created">When the log was written.</param>
public sealed record JiraStatLog(DateTime Started, DateTime Created, long Seconds);

/// <param name="FromDone">The status it left is one of Jira's "done" statuses.</param>
/// <param name="ToDone">The status it reached is one of them.</param>
public sealed record JiraStatMove(DateTime At, string From, string To, bool FromDone, bool ToDone);

/// <summary>An issue in the list a sync compares with what it kept last time.</summary>
public sealed record JiraStatRef(string Key, string Updated, int SubtaskCount);

/// <summary>What the page asks for.</summary>
public class JiraStatisticsQuery
{
    public string? PeriodType { get; init; }
    public string? PeriodValue { get; init; }

    /// <summary>The project category progress is counted on; "*" for every project, empty for the default.</summary>
    public string? Scope { get; init; }
}

public sealed class JiraStatisticsViewModel
{
    public JiraDashboardFilterViewModel Filter { get; set; } = new();
    public string Scope { get; init; } = string.Empty;

    /// <summary>The project categories of the person's own issues, most issues first.</summary>
    public IReadOnlyList<string> Scopes { get; init; } = [];

    /// <summary>Years of the period that were never synced; the figures are missing or not complete then.</summary>
    public IReadOnlyList<int> MissingYears { get; init; } = [];

    /// <summary>The oldest sync among the years of the period (UTC); null when none of them was synced.</summary>
    public DateTime? SyncedAt { get; init; }
    public int IssueCount { get; init; }

    /// <summary>Null when no year of the period was synced.</summary>
    public JiraStatisticsFigures? Figures { get; init; }
}

public sealed class JiraStatisticsFigures
{
    public required JiraStatLogs Logs { get; init; }
    public required JiraStatHours Hours { get; init; }
    public required JiraStatOnTime OnTime { get; init; }
    public required JiraStatVolume Volume { get; init; }
    public required JiraStatBacklog Backlog { get; init; }
    public required JiraStatQuality Quality { get; init; }
    public required JiraStatProgress Progress { get; init; }
    public required JiraStatEstimates Estimates { get; init; }

    /// <summary>Subtasks with hours in the period and no Sub-task Type.</summary>
    public int UntypedCount { get; init; }

    /// <summary>"day" bars, "month" bars for a year.</summary>
    public string BarUnit { get; init; } = "day";
    public IReadOnlyList<JiraStatBar> Bars { get; init; } = [];
    public IReadOnlyList<JiraStatType> Types { get; init; } = [];
}

/// <summary>Work logs of the period by when they were written. PreviousLatePercent is null without an earlier period to compare with.</summary>
public sealed record JiraStatLogs(int Total, int SameDay, int NextDay, int Later, decimal? LatePercent, decimal? PreviousLatePercent);

/// <param name="Expected">Working days so far × hours per day. Public holidays are not known.</param>
/// <param name="ShortDays">Working days before today with some hours, but not a full day.</param>
/// <param name="EmptyDays">Working days before today without any hour (public holidays too).</param>
public sealed record JiraStatHours(decimal Logged, decimal Expected, int ShortDays, int EmptyDays, decimal? Previous);

/// <param name="Total">Finished in the period.</param>
/// <param name="OnTime">Moved to a done status by the due date.</param>
/// <param name="OnTimeByWork">The same, or the last work log is on or before the due date.</param>
public sealed record JiraStatOnTime(int Total, int OnTime, int OnTimeByWork, decimal? Percent, decimal? ByWorkPercent, decimal? PreviousPercent);

public sealed record JiraStatVolume(int Done, int Received, int? PreviousDone, int? PreviousReceived);

/// <summary>Open work as of the last sync, whatever the period is.</summary>
public sealed record JiraStatBacklog(int Open, int Overdue, int NoDue, int Waiting);

public sealed record JiraStatQuality(int Reopened, int Returned, int Rejected);

/// <summary>The "progress" part (15 points) of the yearly review, counted on issues created in the year.</summary>
public sealed class JiraStatProgress
{
    public int Year { get; init; }
    public decimal Score { get; init; }
    public decimal OnTimeScore { get; init; }
    public decimal ControlScore { get; init; }
    public int Done { get; init; }
    public int OnTime { get; init; }
    public int Open { get; init; }
    public int OpenLate { get; init; }
    public int OpenNoDue { get; init; }

    /// <summary>The control score if every open issue without a due date had one that is still to come.</summary>
    public decimal ControlScoreWithDueDates { get; init; }

    /// <summary>How many late open issues have to be settled for the next step of the control score; 0 at the top.</summary>
    public int ToNextStep { get; init; }
    public decimal NextStepScore { get; init; }

    /// <summary>The on-time score if finished work had been closed on the day it was done.</summary>
    public decimal OnTimeScoreIfClosedThen { get; init; }

    /// <summary>Points lost by cause, most first.</summary>
    public IReadOnlyList<JiraStatLoss> Losses { get; init; } = [];
}

/// <param name="Cause">A group of <c>JiraStatistics</c>: closedLate, lateWork, noLog, noDue, or "open" for late open work.</param>
public sealed record JiraStatLoss(string Cause, int Count, decimal Points);

/// <param name="MedianDays">Days from creation to done, the middle value; null when nothing was finished.</param>
public sealed record JiraStatEstimates(int Total, int Equal, int Under, int Over, int None, decimal UnderHours, decimal OverHours, decimal? MedianDays);

/// <summary>One bar of the hours chart, by when the hours were written down.</summary>
public sealed record JiraStatBar(string Key, decimal SameDay, decimal NextDay, decimal Later, decimal Target, bool IsToday, bool IsFuture);

/// <param name="Type">The Sub-task Type; empty for subtasks without one.</param>
/// <param name="Issue">Hours logged on issues that are not subtasks, which have no such type.</param>
public sealed record JiraStatType(string Type, bool Issue, decimal Hours, int Count, decimal? PreviousHours);

/// <summary>The list behind one figure.</summary>
/// <param name="Kind">What a row is: "issue", "log" or "day".</param>
/// <param name="Groups">The groups that have rows, in the order the page offers them.</param>
public sealed record JiraStatItems(string Kind, IReadOnlyList<string> Groups, IReadOnlyList<JiraStatItem> Rows);

public sealed class JiraStatItem
{
    public string Group { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StatusTone { get; init; } = string.Empty;
    public DateTime? Due { get; init; }
    public DateTime? LastWork { get; init; }
    public DateTime? Done { get; init; }

    /// <summary>Issue: its estimate. Day: the hours of a full working day.</summary>
    public decimal EstimateHours { get; init; }

    /// <summary>Issue: every hour logged on it, or the person's hours in the period where the figure counts those. Log and day: its hours.</summary>
    public decimal Hours { get; init; }

    /// <summary>Log: the day of the work. Day: the day.</summary>
    public DateTime? Day { get; init; }

    /// <summary>Log: when it was written.</summary>
    public DateTime? WrittenAt { get; init; }

    /// <summary>Days after the due date, or days between the work and its log.</summary>
    public int DaysLate { get; init; }
}

public sealed class JiraStatSyncRequest : JiraStatisticsQuery
{
    /// <summary>Reads every issue again instead of only those that changed.</summary>
    public bool Full { get; init; }
}
