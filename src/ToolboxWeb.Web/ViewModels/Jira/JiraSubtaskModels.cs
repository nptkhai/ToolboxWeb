namespace ToolboxWeb.Web.ViewModels.Jira;

// Creating subtasks from the Requests screen (Services/JiraSubtaskService.cs).

/// <summary>A subtask as its parent lists it. Read from the issue itself, so one made a moment ago is there.</summary>
public sealed record JiraSubtaskRef(string Key, string Summary, string Status);

/// <summary>What the dialog needs before anything is created: the parent as it is now and what Jira's create screen takes.</summary>
public sealed class JiraSubtaskForm
{
    public string ParentKey { get; init; } = string.Empty;
    public string ParentSummary { get; init; } = string.Empty;
    public string ParentStatus { get; init; } = string.Empty;
    public string ParentStatusCategory { get; init; } = string.Empty;
    public string? ParentDueDate { get; init; }
    public string ParentPriorityId { get; init; } = string.Empty;

    /// <summary>The parent is a subtask itself: Jira has no third level.</summary>
    public bool ParentIsSubtask { get; init; }

    /// <summary>The parent's description as typed (Jira wiki text), to copy.</summary>
    public string ParentDescription { get; init; } = string.Empty;

    public string Project { get; init; } = string.Empty;

    /// <summary>Every subtask of the parent, anyone's.</summary>
    public List<JiraSubtaskRef> Subtasks { get; init; } = [];

    /// <summary>The subtask issue type; empty when this account cannot create one in the project.</summary>
    public string IssueTypeId { get; init; } = string.Empty;

    /// <summary>Fields of the create screen (ids). A field that is not on it is not sent.</summary>
    public List<string> Fields { get; init; } = [];

    /// <summary>The "Sub-task Type" field and its options; empty when the screen does not have it.</summary>
    public string TypeField { get; init; } = string.Empty;
    public List<JiraCatalogItem> Types { get; init; } = [];
    public List<JiraCatalogItem> Priorities { get; init; } = [];
    public string DefaultPriorityId { get; init; } = string.Empty;

    /// <summary>Names of required fields Toolkit cannot fill: the subtask has to be made in Jira.</summary>
    public List<string> OtherRequired { get; init; } = [];
}

/// <summary>The fields sent to Jira for one new subtask; empty ones are left out.</summary>
public sealed class JiraNewSubtask
{
    public string Project { get; init; } = string.Empty;
    public string ParentKey { get; init; } = string.Empty;
    public string IssueTypeId { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string TypeField { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public string PriorityId { get; init; } = string.Empty;

    /// <summary>Jira's own notation: "4h", "1d 2h".</summary>
    public string Estimate { get; init; } = string.Empty;
    public string DueDate { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    /// <summary>Assign it to the signed-in account.</summary>
    public bool AssignToMe { get; init; }
}

/// <summary>Body of POST /JiraRequests/Subtask: one subtask.</summary>
public sealed class JiraSubtaskRequest
{
    public string? ParentKey { get; set; }
    public string? Summary { get; set; }
    public string? TypeId { get; set; }
    public string? PriorityId { get; set; }
    public string? Estimate { get; set; }
    public string? DueDate { get; set; }
    public string? Description { get; set; }

    /// <summary>Move it on to "In Progress" once it exists (Jira creates it in "To Do").</summary>
    public bool Start { get; set; }

    /// <summary>
    /// The parent's subtasks when the dialog opened. One with this title that is not among them was
    /// made by an earlier try, so another try finds it instead of creating a second one.
    /// </summary>
    public List<string> Known { get; set; } = [];

    /// <summary>Only look for the subtask of an earlier try (and start it); never create.</summary>
    public bool CheckOnly { get; set; }
}

public sealed class JiraSubtaskResult
{
    public const string Created = "created";

    /// <summary>An earlier try had already made it.</summary>
    public const string Found = "found";

    /// <summary>Jira refused it: nothing was created.</summary>
    public const string Failed = "failed";

    /// <summary>Asked to look only, and Jira has no such subtask.</summary>
    public const string Missing = "missing";

    /// <summary>Jira did not answer and could not be read either: it may exist.</summary>
    public const string Unknown = "unknown";

    public string Outcome { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string? Message { get; init; }

    /// <summary>Why it exists but could not be moved to "In Progress"; null when it was, or was not asked to.</summary>
    public string? StartError { get; init; }

    /// <summary>The subtask as Jira has it now; null when it could not be read back.</summary>
    public JiraWorkIssue? Issue { get; init; }
}
