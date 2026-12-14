using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Answers about the Workflow catalog for features that handle issues by their workflow
/// (<see cref="IJiraCatalogService.GetWorkflowsAsync"/>; the browser has the same answers in
/// <c>ToolboxJiraCatalog.workflowFor / statusesOf / stepsFrom</c>). Issue types and statuses are
/// accepted by Jira id or by name (case-insensitive), since search results carry names.
/// <para>
/// The catalog has no step ids: to move an issue, ask Jira for its steps at that moment
/// (<c>GET /rest/api/2/issue/{key}/transitions</c>) and pick the one with the same name.
/// </para>
/// </summary>
public sealed class JiraWorkflowLookup
{
    private readonly Dictionary<string, JiraWorkflow> _workflows;
    private readonly Dictionary<string, JiraWorkflowScheme> _schemes;
    private readonly Dictionary<string, JiraCatalogStatus> _statuses;
    private readonly Dictionary<string, string> _projects;

    public JiraWorkflowLookup(JiraWorkflowCatalog catalog)
    {
        Catalog = catalog;
        _workflows = catalog.Workflows.GroupBy(w => w.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _schemes = catalog.Schemes.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // Read back from JSON the dictionary has lost its case-insensitive comparer.
        _projects = new Dictionary<string, string>(catalog.Projects, StringComparer.OrdinalIgnoreCase);
        _statuses = catalog.Statuses.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    public JiraWorkflowCatalog Catalog { get; }

    public JiraWorkflow? Workflow(string name) => _workflows.GetValueOrDefault(name);

    /// <summary>The project of an issue key ("VLUM-900" → "VLUM").</summary>
    public static string ProjectOf(string issueKey)
    {
        var dash = issueKey.LastIndexOf('-');
        return dash > 0 ? issueKey[..dash] : issueKey;
    }

    /// <summary>
    /// The workflow an issue of this project and issue type follows: the scheme's own mapping,
    /// else its default workflow; for a project not in the catalog, the workflow its shared scheme
    /// most likely gives ("inferred"); "unknown" when neither can be told.
    /// </summary>
    public JiraWorkflowMatch WorkflowFor(string projectKey, string issueType)
    {
        var typeId = IssueTypeId(issueType);
        if (!_projects.TryGetValue(projectKey.Trim(), out var schemeId) || !_schemes.TryGetValue(schemeId, out var scheme))
        {
            return Inferred(typeId);
        }

        var name = WorkflowNameIn(scheme, typeId);
        if (name is null)
        {
            return new JiraWorkflowMatch(null, scheme, JiraWorkflowMatch.Unknown);
        }

        return new JiraWorkflowMatch(
            Workflow(name),
            scheme,
            typeId is not null && scheme.IssueTypes.ContainsKey(typeId) ? JiraWorkflowMatch.Mapped : JiraWorkflowMatch.ByDefault);
    }

    private static string? WorkflowNameIn(JiraWorkflowScheme scheme, string? typeId) =>
        typeId is not null && scheme.IssueTypes.TryGetValue(typeId, out var mapped) ? mapped : scheme.DefaultWorkflow;

    // A project the account does not administer is missing from the catalog. Jira lists a shared
    // scheme's projects only partly (TotalProjects is larger), so such a project most likely uses
    // one of those schemes: when all of them send this issue type to the same workflow, that is it.
    private JiraWorkflowMatch Inferred(string? typeId)
    {
        var shared = _schemes.Values.Where(s => (s.TotalProjects ?? 0) > s.Projects.Count).ToList();
        if (shared.Count == 0 && _schemes.Count == 1)
        {
            shared = [.. _schemes.Values];
        }

        var names = shared.Select(s => WorkflowNameIn(s, typeId)).Distinct(StringComparer.Ordinal).ToList();
        return shared.Count > 0 && names is [{ } name] && Workflow(name) is { } workflow
            ? new JiraWorkflowMatch(workflow, shared.Count == 1 ? shared[0] : null, JiraWorkflowMatch.Inferred)
            : new JiraWorkflowMatch(null, null, JiraWorkflowMatch.Unknown);
    }

    /// <summary>The workflow's statuses in Jira's order.</summary>
    public IReadOnlyList<JiraCatalogStatus> StatusesOf(string workflowName) =>
        Workflow(workflowName)?.Statuses.Select(Status).ToList() ?? [];

    /// <summary>The steps an issue in <paramref name="status"/> (id or name) can take in this workflow.</summary>
    public IReadOnlyList<JiraWorkflowStep> StepsFrom(string workflowName, string status)
    {
        var workflow = Workflow(workflowName);
        var statusId = workflow is null ? null : StatusIdIn(workflow, status);
        return statusId is null
            ? []
            : workflow!.Transitions.Where(t => t.From == statusId).Select(t => new JiraWorkflowStep(t.Name, Status(t.To))).ToList();
    }

    /// <summary>The status by id, or a stand-in carrying the id when the catalog does not know it.</summary>
    public JiraCatalogStatus Status(string id) => _statuses.GetValueOrDefault(id) ?? new JiraCatalogStatus(id, id, "undefined");

    private string? IssueTypeId(string issueType)
    {
        var value = issueType.Trim();
        return Catalog.IssueTypes.FirstOrDefault(t => t.Id == value)?.Id
            ?? Catalog.IssueTypes.FirstOrDefault(t => string.Equals(t.Name, value, StringComparison.OrdinalIgnoreCase))?.Id
            ?? (value.Length > 0 && value.All(char.IsAsciiDigit) ? value : null);
    }

    private string? StatusIdIn(JiraWorkflow workflow, string status)
    {
        var value = status.Trim();
        return workflow.Statuses.Contains(value)
            ? value
            : workflow.Statuses.FirstOrDefault(id => string.Equals(Status(id).Name, value, StringComparison.OrdinalIgnoreCase));
    }
}
