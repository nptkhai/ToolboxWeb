namespace ToolboxWeb.Web.ViewModels.Jira;

// The Project tree screen (/project-tree.html, Controllers/JiraTreeController.cs): every issue of a
// project with what tells its parent, one branch in full, and creating an issue in a branch. The
// page puts the tree together itself (Content/js/jira-tree-rules.js).

/// <summary>An issue as the tree lists it.</summary>
public sealed class JiraTreeIssue
{
    public string Key { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public bool Subtask { get; init; }
    public string StatusId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;

    /// <summary>Jira's status category key: "new", "indeterminate" or "done".</summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>The issue a subtask belongs to.</summary>
    public string Parent { get; init; } = string.Empty;

    /// <summary>Its Epic Link; empty for a subtask or an issue without one.</summary>
    public string Epic { get; init; } = string.Empty;
}

/// <summary>"Parent is parent of Child", as an issue link says it (nested epics are linked this way).</summary>
public sealed record JiraTreeLink(string Parent, string Child);

/// <summary>One page of a project's issues, in Jira's rank order.</summary>
public sealed record JiraTreePage(List<JiraTreeIssue> Issues, int Total);

/// <summary>A project's issues without their subtasks, or its subtasks alone.</summary>
public sealed class JiraTreeData
{
    public string Project { get; init; } = string.Empty;

    /// <summary>yyyy-MM-dd in the app time zone.</summary>
    public string Today { get; init; } = string.Empty;
    public List<JiraTreeIssue> Issues { get; init; } = [];
    public List<JiraTreeLink> Links { get; init; } = [];
    public int Total { get; init; }

    /// <summary>Jira has more than were read (<see cref="Services.JiraTreeService.MaxIssues"/>).</summary>
    public bool Truncated { get; init; }
}

/// <summary>An issue with its hours, its subtasks' included, as Jira adds them up.</summary>
public sealed class JiraTreeRow
{
    public JiraWorkIssue Issue { get; init; } = new();
    public long EstimateSeconds { get; init; }
    public long SpentSeconds { get; init; }
    public long LeftSeconds { get; init; }

    /// <summary>The same in hours; filled by the service.</summary>
    public decimal EstimateHours { get; set; }
    public decimal SpentHours { get; set; }
    public decimal LeftHours { get; set; }
}

/// <summary>The other end of an issue link.</summary>
/// <param name="Relation">How this issue stands to it, in Jira's words ("is parent of", "blocks").</param>
public sealed record JiraIssueLink(string Relation, string Key, string Summary, string Type, string Status, string Category);

/// <summary>What the right column shows of one issue.</summary>
public sealed class JiraBranch
{
    public JiraTreeRow Row { get; init; } = new();
    public string Creator { get; init; } = string.Empty;

    /// <summary>The description as Jira renders it (HTML); the page always cleans it with DOMPurify.</summary>
    public string DescriptionHtml { get; init; } = string.Empty;
    public string Epic { get; init; } = string.Empty;
    public List<JiraIssueLink> Links { get; init; } = [];
}

/// <summary>Body of POST /JiraTree/Rows.</summary>
public sealed class JiraTreeRowsRequest
{
    public List<string> Keys { get; set; } = [];
}

// ------------------------------------------------------------------ creating an issue

/// <summary>An issue type this account may create in the project, with its create screen.</summary>
public sealed class JiraIssueTypeForm
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;

    /// <summary>Fields of the create screen (ids). A field that is not on it is not sent.</summary>
    public List<string> Fields { get; init; } = [];

    /// <summary>The screen takes an Epic Link.</summary>
    public bool TakesEpic { get; init; }
    public List<JiraCatalogItem> Priorities { get; init; } = [];
    public string DefaultPriorityId { get; init; } = string.Empty;

    /// <summary>Names of required fields Toolkit cannot fill: such an issue has to be made in Jira.</summary>
    public List<string> OtherRequired { get; init; } = [];
}

/// <summary>What can be created in a project, and what the dialog needs before anything is.</summary>
public sealed class JiraIssueForm
{
    public string Project { get; init; } = string.Empty;

    /// <summary>The issue types this account may create, epics left out.</summary>
    public List<JiraIssueTypeForm> Types { get; init; } = [];

    /// <summary>Whether it may create subtasks.</summary>
    public bool Subtask { get; init; }

    /// <summary>The epic the issue goes under, as it is now; null for one right under the project.</summary>
    public JiraWorkIssue? Epic { get; set; }

    /// <summary>The highest issue number of the project now: an issue made later has a higher one.</summary>
    public int LastNumber { get; set; }

    /// <summary>The account's own issues of the last day here, to tell a title used twice.</summary>
    public List<JiraSubtaskRef> Recent { get; set; } = [];

    /// <summary>The account's name in Jira, as the assignee takes it.</summary>
    public string Me { get; set; } = string.Empty;
}

/// <summary>The fields sent to Jira for one new issue; empty ones are left out.</summary>
public sealed class JiraNewIssue
{
    public string Project { get; init; } = string.Empty;

    /// <summary>The epic it goes under; empty for one right under the project.</summary>
    public string EpicKey { get; init; } = string.Empty;
    public string IssueTypeId { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string PriorityId { get; init; } = string.Empty;

    /// <summary>Jira's own notation: "4h", "1d 2h".</summary>
    public string Estimate { get; init; } = string.Empty;
    public string DueDate { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    /// <summary>The account it is given to; empty leaves it to Jira's own rule.</summary>
    public string AssigneeName { get; init; } = string.Empty;
}

/// <summary>Body of POST /JiraTree/Issue: one issue.</summary>
public sealed class JiraIssueRequest
{
    public string? Project { get; set; }
    public string? EpicKey { get; set; }
    public string? TypeId { get; set; }
    public string? Summary { get; set; }
    public string? PriorityId { get; set; }
    public string? Estimate { get; set; }
    public string? DueDate { get; set; }
    public string? Description { get; set; }
    public string? AssigneeName { get; set; }

    /// <summary>
    /// The project's highest issue number when the dialog opened. An issue of this account with this
    /// title and a higher number was made by an earlier try, so another try finds it.
    /// </summary>
    public int LastNumber { get; set; }

    /// <summary>Only look for the issue of an earlier try; never create.</summary>
    public bool CheckOnly { get; set; }
}

public sealed class JiraIssueResult
{
    /// <summary>One of the outcomes of <see cref="JiraSubtaskResult"/>.</summary>
    public string Outcome { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string? Message { get; init; }

    /// <summary>The new issue as the tree lists it; null when it could not be read back.</summary>
    public JiraTreeIssue? Issue { get; init; }
}
