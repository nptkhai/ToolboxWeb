namespace ToolboxWeb.Web.ViewModels.Jira;

// The Schedule screen (/schedule.html, Controllers/JiraScheduleController.cs). A subtask's due date
// is the day it is planned for; everything else (locks, settings, the plan not yet written) stays
// in the browser.

/// <summary>What the board needs: the lists of the Requests screen, and what a parent's date has to respect.</summary>
public sealed class JiraScheduleData
{
    /// <summary>Today in the app time zone, yyyy-MM-dd.</summary>
    public string Today { get; init; } = string.Empty;

    /// <summary>The account's name in Jira: a parent of somebody else is only changed when asked for.</summary>
    public string Me { get; init; } = string.Empty;

    public List<JiraWorkIssue> Subtasks { get; init; } = [];
    public List<JiraWorkIssue> Parents { get; init; } = [];
    public List<string> Unclaimed { get; init; } = [];

    /// <summary>Parent key → the latest due date among other people's open subtasks. Only the date: their subtasks are never listed (owner decision 2026-12-22).</summary>
    public Dictionary<string, string> OthersDue { get; init; } = [];

    public bool Truncated { get; init; }
}

/// <summary>One issue of POST /JiraSchedule/Save.</summary>
public sealed class JiraScheduleChange
{
    public string? Key { get; set; }

    /// <summary>False when only the estimate is written.</summary>
    public bool SetDueDate { get; set; }

    /// <summary>yyyy-MM-dd; null or empty clears it.</summary>
    public string? DueDate { get; set; }

    /// <summary>The due date the page saw: another one in Jira means somebody moved it meanwhile.</summary>
    public string? PreviousDueDate { get; set; }

    /// <summary>First estimate of a subtask that has none.</summary>
    public int? EstimateMinutes { get; set; }
}

public sealed class JiraScheduleSaveRequest
{
    public List<JiraScheduleChange> Changes { get; set; } = [];
}

/// <summary>What became of one issue; Issue is its row as Jira has it now, null when it could not be read.</summary>
public sealed class JiraScheduleResult
{
    public const string Saved = "saved";
    public const string Failed = "failed";

    /// <summary>Changed in Jira since the page read it: nothing was written.</summary>
    public const string Conflict = "conflict";

    public string Key { get; init; } = string.Empty;
    public string Outcome { get; init; } = Failed;
    public string? Message { get; init; }
    public JiraWorkIssue? Issue { get; init; }
}

/// <summary>What <see cref="IJiraClient.UpdatePlanAsync"/> writes to one issue.</summary>
public sealed record JiraPlanUpdate(bool SetDueDate, string? DueDate, int? EstimateMinutes, int SpentMinutes);
