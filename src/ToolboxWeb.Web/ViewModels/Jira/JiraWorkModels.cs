namespace ToolboxWeb.Web.ViewModels.Jira;

// The Workflow screen (/workflow.html, Controllers/JiraWorkflowController.cs): issues with the
// fields that screen shows, read per workflow tab, and one issue's text and comments.

/// <summary>An issue as the Workflow screen lists it.</summary>
public sealed class JiraWorkIssue
{
    /// <summary>Asks a search for <see cref="SubTaskType"/>; the client puts the id this Jira has for the field in its place.</summary>
    public const string SubTaskTypeField = "sub-task-type";

    public string Key { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Project { get; set; } = string.Empty;
    public string StatusId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;

    /// <summary>Jira's status category key: "new", "indeterminate" or "done".</summary>
    public string StatusCategory { get; set; } = string.Empty;

    /// <summary>"todo", "doing" or "done" (Services/JiraStatus.cs); filled by the service.</summary>
    public string StatusTone { get; set; } = string.Empty;

    /// <summary>A waiting status (JiraRules): in progress, never late.</summary>
    public bool IsWaiting { get; set; }

    public string IssueTypeId { get; set; } = string.Empty;
    public string IssueType { get; set; } = string.Empty;
    public bool Subtask { get; set; }
    public string Priority { get; set; } = string.Empty;
    public string Assignee { get; set; } = string.Empty;
    public string AssigneeName { get; set; } = string.Empty;

    /// <summary>Who created it; only when one issue is read by its key.</summary>
    public string CreatorName { get; set; } = string.Empty;
    public string Reporter { get; set; } = string.Empty;

    /// <summary>yyyy-MM-dd, or null.</summary>
    public string? DueDate { get; set; }

    /// <summary>Days past the due date while open and not waiting; 0 otherwise. Filled by the service.</summary>
    public int DaysLate { get; set; }

    public long? EstimateSeconds { get; set; }

    /// <summary>Original estimate in hours (Jira's hours per day for "1d"); filled by the service.</summary>
    public decimal? EstimateHours { get; set; }

    /// <summary>Time logged on it so far, by anyone.</summary>
    public long? SpentSeconds { get; set; }

    /// <summary>The same in hours; filled by the service.</summary>
    public decimal LoggedHours { get; set; }

    /// <summary>Last change in the app time zone.</summary>
    public DateTime? Updated { get; set; }

    public string Parent { get; set; } = string.Empty;
    public string ParentSummary { get; set; } = string.Empty;

    /// <summary>When it was created, in the app time zone; only when the search asked for "created".</summary>
    public DateTime? Created { get; set; }

    /// <summary>The "Sub-task Type" field (Developing, Meeting…); only when the search asked for <see cref="SubTaskTypeField"/>.</summary>
    public string SubTaskType { get; set; } = string.Empty;

    /// <summary>How many subtasks it has; only when the search asked for "subtasks".</summary>
    public int? SubtaskCount { get; set; }
}

/// <summary>One page of issues for a tab; Truncated when Jira has more than were read.</summary>
public sealed class JiraWorkSearchResult
{
    public List<JiraWorkIssue> Issues { get; init; } = [];
    public int Total { get; init; }
    public bool Truncated { get; init; }

    /// <summary>Jira's warnings about the query (a project in it that this account cannot see…).</summary>
    public List<string> Warnings { get; init; } = [];
}

public sealed class JiraIssueComment
{
    public string Id { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;

    /// <summary>Written by the signed-in account; never marked as new.</summary>
    public bool Mine { get; init; }
    public DateTime? Created { get; init; }

    /// <summary>The comment as Jira renders it (HTML); the page always cleans it with DOMPurify.</summary>
    public string BodyHtml { get; init; } = string.Empty;
}

/// <summary>What the detail of an issue adds to its list row: the description, the files and the comments.</summary>
public sealed class JiraIssueDetail
{
    public string Key { get; init; } = string.Empty;

    /// <summary>The issue as the lists show it, read just now: the parent of a subtask has no row of its own on every screen.</summary>
    public JiraWorkIssue? Issue { get; init; }

    /// <summary>Every file attached to it, oldest first, also those no text mentions.</summary>
    public List<JiraAttachment> Attachments { get; init; } = [];

    /// <summary>The description as Jira renders it (HTML); the page always cleans it with DOMPurify.</summary>
    public string DescriptionHtml { get; init; } = string.Empty;

    public DateTime? Created { get; init; }
    public List<JiraIssueComment> Comments { get; init; } = [];
    public int CommentTotal { get; init; }
}

/// <summary>Body of POST /JiraWorkflow/Search.</summary>
public sealed class JiraWorkSearchRequest
{
    public string? Jql { get; set; }
}

/// <summary>Body of POST /JiraWorkflow/Count: the queries of the tabs not open, counted only.</summary>
public sealed class JiraWorkCountRequest
{
    public List<string> Jqls { get; set; } = [];
}

// ------------------------------------------------------------------ status changes (stage B)

/// <summary>
/// A step Jira offers for an issue now (GET /rest/api/2/issue/{key}/transitions?expand=transitions.fields).
/// </summary>
/// <param name="HasResolution">The step's screen has the Resolution field.</param>
/// <param name="NeedsResolution">…and Jira requires it.</param>
/// <param name="OtherRequired">Names of other required fields Toolkit cannot fill: the step is done in Jira.</param>
/// <param name="NeedsSummary">The step's screen insists on the title: the one the issue has is sent along, unchanged.</param>
public sealed record JiraTransitionOption(
    string Id,
    string Name,
    string ToStatusId,
    string ToStatus,
    string ToCategory,
    bool HasResolution,
    bool NeedsResolution,
    List<string> OtherRequired,
    bool NeedsSummary = false);

/// <summary>One step of a requested change: the status it leads to and, when known, the step's name.</summary>
public sealed class JiraTransitionStep
{
    public string? To { get; set; }
    public string? Name { get; set; }
}

/// <summary>One issue to move, through one or more steps.</summary>
public sealed class JiraTransitionItem
{
    public string? Key { get; set; }

    /// <summary>The status the page saw (id); a different status in Jira means someone moved it meanwhile.</summary>
    public string? From { get; set; }

    public List<JiraTransitionStep> Steps { get; set; } = [];
}

/// <summary>Body of POST /JiraWorkflow/Check and /JiraWorkflow/Transition.</summary>
public sealed class JiraTransitionRequest
{
    public List<JiraTransitionItem> Items { get; set; } = [];

    /// <summary>Resolution (id) for the steps whose screen asks for it.</summary>
    public string? ResolutionId { get; set; }
}

/// <summary>What Jira says about an issue's first step before anything is written.</summary>
public sealed class JiraTransitionCheck
{
    public string Key { get; init; } = string.Empty;
    public bool Ok { get; init; }
    public string? Message { get; init; }
    public bool NeedsResolution { get; init; }
    public bool OffersResolution { get; init; }
}

/// <summary>What happened to one issue; Issue is its row as Jira has it now (null when it could not be read).</summary>
public sealed class JiraTransitionResult
{
    public string Key { get; init; } = string.Empty;
    public bool Ok { get; init; }
    public int StepsDone { get; init; }
    public int StepsTotal { get; init; }
    public string? Message { get; init; }
    public JiraWorkIssue? Issue { get; set; }
}

/// <summary>The parent of subtasks in a dialog: the issue, how many subtasks it has (anyone's), and the open ones.</summary>
public sealed record JiraParentState(JiraWorkIssue Issue, int Subtasks, int Open, List<JiraOpenSubtask> OpenSubtasks);

/// <summary>DueDate: yyyy-MM-dd, or null.</summary>
public sealed record JiraOpenSubtask(string Key, string? DueDate);

/// <summary>Body of POST /JiraWorkflow/Parents.</summary>
public sealed class JiraParentsRequest
{
    public List<string> Keys { get; set; } = [];
}
