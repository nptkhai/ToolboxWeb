namespace ToolboxWeb.Web.ViewModels.Jira;

// Workflows read from Jira for the Workflow catalog (Services/JiraWorkflowReader.cs), through the
// project administration API (/rest/projectconfig/1/...). Plain records, stored as they are
// (camelCase JSON) in the "workflows" catalog.

/// <summary>One mapping of a workflow scheme: a workflow and the issue types (ids) that use it.</summary>
/// <param name="Default">The scheme's default workflow: used by every issue type without a mapping of its own.</param>
public sealed record JiraWorkflowSchemeMapping(string Workflow, bool Default, List<string> IssueTypes);

/// <summary>A project's workflow scheme as /rest/projectconfig/1/workflowscheme/{key} answers it.</summary>
/// <param name="TotalProjects">How many projects share the scheme, as Jira counts them.</param>
/// <param name="SharedProjects">Keys of the other projects Jira lists as sharing it.</param>
public sealed record JiraWorkflowSchemeInfo(
    string Id,
    string Name,
    int? TotalProjects,
    List<string> SharedProjects,
    List<JiraWorkflowSchemeMapping> Mappings);

/// <summary>One step of a workflow: from a status to another, by its name.</summary>
public sealed record JiraWorkflowTransition(string From, string To, string Name);

/// <summary>A workflow as /rest/projectconfig/1/workflow answers it.</summary>
/// <param name="Statuses">Every status of the workflow, in the order Jira lists them.</param>
public sealed record JiraWorkflowInfo(
    string Name,
    string? Id,
    string DisplayName,
    string Description,
    List<JiraCatalogStatus> Statuses,
    List<JiraWorkflowTransition> Transitions);

/// <summary>A workflow scheme in the catalog.</summary>
/// <param name="DefaultWorkflow">Used by every issue type that has no mapping of its own; null when Jira names none.</param>
/// <param name="IssueTypes">Issue type id → workflow name, for the issue types the scheme maps itself.</param>
/// <param name="Projects">Projects known to use it: read ones and the ones Jira lists as sharing it.</param>
public sealed record JiraWorkflowScheme(
    string Id,
    string Name,
    int? TotalProjects,
    string? DefaultWorkflow,
    Dictionary<string, string> IssueTypes,
    List<string> Projects);

/// <summary>A workflow in the catalog.</summary>
/// <param name="Statuses">Status ids in the order Jira lists them.</param>
public sealed record JiraWorkflow(
    string Name,
    string? Id,
    string DisplayName,
    string Description,
    List<string> Statuses,
    List<JiraWorkflowTransition> Transitions);

/// <summary>
/// The Workflow catalog: schemes, which project uses which scheme, workflows with their statuses
/// and steps, and the statuses and issue types they refer to (so that lookups work on their own).
/// Workflows are keyed by name, as Jira keys them; everything else by Jira's id.
/// </summary>
public sealed class JiraWorkflowCatalog
{
    public List<JiraWorkflowScheme> Schemes { get; init; } = [];

    /// <summary>Project key → scheme id.</summary>
    public Dictionary<string, string> Projects { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<JiraWorkflow> Workflows { get; init; } = [];
    public List<JiraCatalogStatus> Statuses { get; init; } = [];
    public List<JiraCatalogIssueType> IssueTypes { get; init; } = [];

    /// <summary>Projects Jira listed when this was read.</summary>
    public int ProjectsTotal { get; init; }

    /// <summary>Projects whose scheme this account could read itself (it administers them).</summary>
    public int ProjectsRead { get; init; }

    /// <summary>Workflows a scheme names but Jira would not show.</summary>
    public List<string> Missing { get; init; } = [];
}

/// <summary>Which workflow an issue of one project and issue type follows (Services/JiraWorkflowLookup.cs).</summary>
/// <param name="Source">"mapped" (the scheme names it for the issue type), "default" (the scheme's default) or "unknown".</param>
public sealed record JiraWorkflowMatch(JiraWorkflow? Workflow, JiraWorkflowScheme? Scheme, string Source)
{
    public const string Mapped = "mapped";
    public const string ByDefault = "default";

    /// <summary>
    /// The project is not in the catalog, but a scheme read is shared with projects this account
    /// cannot see (Jira counts more projects than it lists), and every such scheme sends this
    /// issue type to the same workflow: the project most likely uses it. Check the issue's status.
    /// </summary>
    public const string Inferred = "inferred";

    public const string Unknown = "unknown";
}

/// <summary>A step that can be taken from a status, with the status it leads to.</summary>
public sealed record JiraWorkflowStep(string Name, JiraCatalogStatus To);
