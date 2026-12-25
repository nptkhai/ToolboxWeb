namespace ToolboxWeb.Web.ViewModels.Jira;

// Logging time from the Requests screen (Services/JiraWorklogService.cs).

/// <summary>One work log of the signed-in account. Started: app time zone, no kind.</summary>
public sealed record JiraOwnLog(string Id, DateTime Started, long Seconds);

/// <summary>An issue's time as Jira has it now, read from the issue itself (not the search index).</summary>
public sealed class JiraIssueTime
{
    public string Key { get; init; } = string.Empty;
    public long EstimateSeconds { get; init; }

    /// <summary>Everybody's logs together.</summary>
    public long SpentSeconds { get; init; }
    public long RemainingSeconds { get; init; }
    public List<JiraOwnLog> Mine { get; init; } = [];
}

/// <summary>A field the WorklogPRO add-on puts on every work log ("Over Time?").</summary>
public sealed record JiraLogAttribute(int Id, string Name, string Type, bool Required, string DefaultValue);

/// <summary>One work log to send.</summary>
public sealed class JiraNewLog
{
    public string IssueKey { get; init; } = string.Empty;

    /// <summary>App time zone, no kind.</summary>
    public DateTime Started { get; init; }
    public long Seconds { get; init; }
    public string Comment { get; init; } = string.Empty;

    /// <summary>What happens to the remaining estimate: "auto", "leave" or "zero".</summary>
    public string Remaining { get; init; } = JiraLogRemaining.Auto;

    /// <summary>WorklogPRO's fields (id → value); null sends the log through Jira's own API.</summary>
    public IReadOnlyDictionary<int, string>? Attributes { get; init; }
}

public static class JiraLogRemaining
{
    public const string Auto = "auto";
    public const string Leave = "leave";
    public const string Zero = "zero";
}

/// <summary>What the log dialog needs before anything is written.</summary>
public sealed class JiraLogForm
{
    public List<JiraIssueTime> Issues { get; init; } = [];

    /// <summary>The add-on's overtime box as Jira names it; null when this Jira has none.</summary>
    public string? Overtime { get; init; }

    /// <summary>
    /// Issue key → how many days back WorklogPRO lets this account log there. An issue that is not
    /// listed has no limit (none is set, or a project role lifts it), or it could not be read.
    /// </summary>
    public Dictionary<string, int> DaysBack { get; init; } = [];
    public decimal HoursPerDay { get; init; }

    /// <summary>WorklogPRO is set to refuse logs without a text.</summary>
    public bool CommentRequired { get; init; }

    /// <summary>Statuses that wait for somebody else: time spent in them is not work.</summary>
    public List<string> WaitingStatuses { get; init; } = [];
}

/// <summary>What the person already logged on one day.</summary>
public sealed class JiraLogDay
{
    public string Date { get; init; } = string.Empty;
    public bool WorkingDay { get; init; }
    public List<JiraLogDayEntry> Logs { get; init; } = [];
}

/// <summary>Start: minutes after midnight.</summary>
public sealed record JiraLogDayEntry(string Key, int Start, long Seconds);

/// <summary>
/// What the Schedule screen needs to know about past days (GET /JiraSchedule/Past). A due date says
/// when work was planned; only the logs say how full a day really was.
/// </summary>
public sealed class JiraPastLogs
{
    /// <summary>The first day that was read, yyyy-MM-dd.</summary>
    public string From { get; init; } = string.Empty;

    /// <summary>One entry per day and issue, today's too.</summary>
    public List<JiraPastLog> Logs { get; init; } = [];

    /// <summary>Project key → how many days back a log is taken; a project without a limit is missing. Null when the limits could not be read.</summary>
    public Dictionary<string, int>? DaysBack { get; init; }
}

public sealed record JiraPastLog(string Date, string Key, long Seconds);

/// <summary>Body of POST /JiraRequests/Worklog: one log on one issue.</summary>
public sealed class JiraLogRequest
{
    public string? Key { get; set; }

    /// <summary>yyyy-MM-ddTHH:mm in the app time zone.</summary>
    public string? Started { get; set; }
    public long Seconds { get; set; }
    public string? Comment { get; set; }
    public bool Overtime { get; set; }
    public string? Remaining { get; set; }

    /// <summary>
    /// Ids of the person's logs on the issue when the dialog opened. One with the same start and
    /// length that is not among them was made by an earlier try: another try finds it.
    /// </summary>
    public List<string> Known { get; set; } = [];

    /// <summary>Only look for the log of an earlier try; never write one.</summary>
    public bool CheckOnly { get; set; }
}

/// <summary>Body of POST /JiraRequests/DeleteWorklog: a log the dialog has just written.</summary>
public sealed class JiraLogDeleteRequest
{
    public string? Key { get; set; }
    public string? Id { get; set; }

    /// <summary>As it was written: a log somebody changed since is left alone.</summary>
    public string? Started { get; set; }
    public long Seconds { get; set; }
    public string? Remaining { get; set; }

    /// <summary>The remaining estimate before the log and right after it, in seconds.</summary>
    public long Before { get; set; }
    public long After { get; set; }
}

public sealed class JiraLogResult
{
    public const string Created = "created";
    public const string Found = "found";
    public const string Failed = "failed";
    public const string Missing = "missing";
    public const string Unknown = "unknown";
    public const string Deleted = "deleted";

    public string Outcome { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string? Message { get; init; }

    /// <summary>The log is there, but its overtime box is not what was asked for.</summary>
    public string? Warning { get; init; }

    /// <summary>The issue's time after the log; null when it could not be read.</summary>
    public JiraIssueTime? Time { get; init; }
}
