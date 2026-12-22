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

    /// <summary>How many days back WorklogPRO is set to allow; null when there is no limit or it is not known.</summary>
    public int? DaysBack { get; init; }
    public decimal HoursPerDay { get; init; }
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

public sealed class JiraLogResult
{
    public const string Created = "created";
    public const string Found = "found";
    public const string Failed = "failed";
    public const string Missing = "missing";
    public const string Unknown = "unknown";

    public string Outcome { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string? Message { get; init; }

    /// <summary>The log is there, but its overtime box is not what was asked for.</summary>
    public string? Warning { get; init; }

    /// <summary>The issue's time after the log; null when it could not be read.</summary>
    public JiraIssueTime? Time { get; init; }
}
