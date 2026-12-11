namespace ToolboxWeb.Web.ViewModels.Jira;

public interface IJiraClient : IDisposable
{
    string BaseUrl { get; }
    string Username { get; }
    Task LoginAsync(CancellationToken cancellationToken = default);
    Task LogoutAsync(CancellationToken cancellationToken = default);
    Task<string> GetCurrentUserDisplayNameAsync(CancellationToken cancellationToken = default);
    Task<List<JiraFilter>> GetFavouriteFiltersAsync(CancellationToken cancellationToken = default);
    Task<List<JiraUser>> GetUsersAsync(CancellationToken cancellationToken = default);
    Task<List<JiraIssue>> SearchIssuesAsync(string jql, bool includeWorklogs = true, CancellationToken cancellationToken = default);

    // Catalogs (reference data), read only when the user presses "Sync" (JiraCatalogService).
    Task<List<JiraCatalogProject>> GetProjectsAsync(CancellationToken cancellationToken = default);
    Task<List<JiraCatalogStatus>> GetStatusesAsync(CancellationToken cancellationToken = default);
    Task<List<JiraCatalogIssueType>> GetIssueTypesAsync(CancellationToken cancellationToken = default);
    Task<List<JiraCatalogItem>> GetPrioritiesAsync(CancellationToken cancellationToken = default);
    Task<List<JiraCatalogItem>> GetResolutionsAsync(CancellationToken cancellationToken = default);
    Task<List<JiraCatalogField>> GetFieldsAsync(CancellationToken cancellationToken = default);
    Task<JiraServerConfig> GetServerConfigAsync(CancellationToken cancellationToken = default);

    /// <summary>The values of the "Sub-task Type" field: the field's options plus the values seen on the user's subtasks.</summary>
    Task<List<string>> GetSubTaskTypesAsync(CancellationToken cancellationToken = default);

    Task<List<JiraCatalogVersion>> GetVersionsAsync(string projectKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// The project's workflow scheme (/rest/projectconfig/1/workflowscheme/{key}, Jira's own
    /// project administration API); null when this account does not administer the project.
    /// </summary>
    Task<JiraWorkflowSchemeInfo?> GetWorkflowSchemeAsync(string projectKey, CancellationToken cancellationToken = default);

    /// <summary>A workflow's statuses and steps (/rest/projectconfig/1/workflow), read through a project that uses it; null when Jira does not show it.</summary>
    Task<JiraWorkflowInfo?> GetWorkflowAsync(string workflowName, string projectKey, CancellationToken cancellationToken = default);

    // The Workflow screen (Services/JiraWorkService.cs).

    /// <summary>Issues of a query with the Workflow screen's fields, at most <paramref name="maxIssues"/>; the query goes in the body (POST), with Jira's checks set to warn.</summary>
    Task<JiraWorkSearchResult> SearchWorkAsync(string jql, int maxIssues, CancellationToken cancellationToken = default);

    /// <summary>How many issues a query finds, without reading them.</summary>
    Task<int> CountIssuesAsync(string jql, CancellationToken cancellationToken = default);

    /// <summary>One issue's description and comments, as Jira renders them (HTML).</summary>
    Task<JiraIssueDetail> GetIssueDetailAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>The steps Jira offers for an issue now, with the fields their screens ask for.</summary>
    Task<List<JiraTransitionOption>> GetTransitionsAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Takes one step; the resolution (id) is sent only when given.</summary>
    Task TransitionAsync(string issueKey, string transitionId, string? resolutionId, CancellationToken cancellationToken = default);

    /// <summary>Sets (or clears, with null) the due date of one issue.</summary>
    Task UpdateDueDateAsync(string issueKey, DateTime? dueDate, CancellationToken cancellationToken = default);
}
