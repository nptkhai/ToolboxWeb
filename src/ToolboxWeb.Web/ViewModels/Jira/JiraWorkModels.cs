namespace ToolboxWeb.Web.ViewModels.Jira;

// The Workflow screen (/workflow.html, Controllers/JiraWorkflowController.cs): issues with the
// fields that screen shows, read per workflow tab, and one issue's text and comments.

/// <summary>An issue as the Workflow screen lists it.</summary>
public sealed class JiraWorkIssue
{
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
    public string Reporter { get; set; } = string.Empty;

    /// <summary>yyyy-MM-dd, or null.</summary>
    public string? DueDate { get; set; }

    /// <summary>Days past the due date while open and not waiting; 0 otherwise. Filled by the service.</summary>
    public int DaysLate { get; set; }

    public long? EstimateSeconds { get; set; }

    /// <summary>Original estimate in hours (Jira's hours per day for "1d"); filled by the service.</summary>
    public decimal? EstimateHours { get; set; }

    /// <summary>Last change in the app time zone.</summary>
    public DateTime? Updated { get; set; }

    public string Parent { get; set; } = string.Empty;
    public string ParentSummary { get; set; } = string.Empty;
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
    public string Author { get; init; } = string.Empty;
    public DateTime? Created { get; init; }

    /// <summary>The comment as Jira renders it (HTML); the page always cleans it with DOMPurify.</summary>
    public string BodyHtml { get; init; } = string.Empty;
}

/// <summary>What the detail of an issue adds to its list row: the description and the comments.</summary>
public sealed class JiraIssueDetail
{
    public string Key { get; init; } = string.Empty;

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
