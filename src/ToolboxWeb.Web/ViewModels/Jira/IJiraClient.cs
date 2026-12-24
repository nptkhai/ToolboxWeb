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

    /// <summary>
    /// Issues of a query with the Workflow screen's fields, at most <paramref name="maxIssues"/>; the query goes in the
    /// body (POST), with Jira's checks set to warn. <paramref name="extraFields"/>: "created" and "subtasks" when a screen needs them.
    /// </summary>
    Task<JiraWorkSearchResult> SearchWorkAsync(string jql, int maxIssues, IReadOnlyList<string>? extraFields = null, CancellationToken cancellationToken = default);

    /// <summary>How many issues a query finds, without reading them.</summary>
    Task<int> CountIssuesAsync(string jql, CancellationToken cancellationToken = default);

    /// <summary>One issue's description and comments, as Jira renders them (HTML).</summary>
    Task<JiraIssueDetail> GetIssueDetailAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Status changes of several issues, oldest first; an issue this account cannot see is left out.</summary>
    Task<Dictionary<string, List<JiraStatusMove>>> GetStatusHistoryAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default);

    /// <summary>One issue's status changes and work logs.</summary>
    Task<JiraIssueTimeline> GetTimelineAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>The steps Jira offers for an issue now, with the fields their screens ask for.</summary>
    Task<List<JiraTransitionOption>> GetTransitionsAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Takes one step; the resolution (id) is sent only when given.</summary>
    Task TransitionAsync(string issueKey, string transitionId, string? resolutionId, CancellationToken cancellationToken = default);

    // Creating subtasks (Services/JiraSubtaskService.cs).

    /// <summary>The account's name in Jira, as fields such as "assignee" take it.</summary>
    Task<string> GetMyNameAsync(CancellationToken cancellationToken = default);

    /// <summary>One issue with the list's fields, its creation date and creator, read by its key (not from the search index); null when Jira has none.</summary>
    Task<JiraWorkIssue?> GetWorkIssueAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Every subtask of a parent, read from the parent (not from the search index).</summary>
    Task<List<JiraSubtaskRef>> GetSubtasksOfAsync(string parentKey, CancellationToken cancellationToken = default);

    /// <summary>The parent as it is now and what Jira's create screen for a subtask of it takes.</summary>
    Task<JiraSubtaskForm> GetSubtaskFormAsync(string parentKey, CancellationToken cancellationToken = default);

    /// <summary>Creates one subtask and returns its key.</summary>
    Task<string> CreateSubtaskAsync(JiraNewSubtask subtask, CancellationToken cancellationToken = default);

    // The Project tree screen (Services/JiraTreeService.cs, Services/JiraIssueCreateService.cs).

    /// <summary>One page of a project's issues (subtasks: its subtasks alone, else everything but them), in Jira's rank order.</summary>
    Task<JiraTreePage> GetTreePageAsync(string project, bool subtasks, int startAt, int maxResults, CancellationToken cancellationToken = default);

    /// <summary>The "is parent of" links that start in a project; empty when this Jira has no such link type.</summary>
    Task<List<JiraTreeLink>> GetParentLinksAsync(string project, CancellationToken cancellationToken = default);

    /// <summary>One issue in full, read by its key.</summary>
    Task<JiraBranch> GetBranchAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Several issues with their hours; one this account cannot see is left out.</summary>
    Task<List<JiraTreeRow>> GetTreeRowsAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default);

    /// <summary>The issue types this account may create in a project, with what their create screens take.</summary>
    Task<JiraIssueForm> GetIssueFormAsync(string project, CancellationToken cancellationToken = default);

    /// <summary>The highest issue number of a project the search index knows; 0 when it has no issue.</summary>
    Task<int> GetLastNumberAsync(string project, CancellationToken cancellationToken = default);

    /// <summary>Creates one issue and returns its key.</summary>
    Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default);

    // Logging time (Services/JiraWorklogService.cs).

    /// <summary>An issue's estimate, time spent and left, and the signed-in account's own logs, read by its key.</summary>
    Task<JiraIssueTime> GetIssueTimeAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>The fields WorklogPRO asks for on a log of this issue; null when this Jira does not have the add-on.</summary>
    Task<List<JiraLogAttribute>?> GetLogAttributesAsync(string issueKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many days back WorklogPRO lets this account log on each issue; issues without a limit are
    /// left out (none is set, or the account has a project role that lifts it).
    /// </summary>
    Task<Dictionary<string, int>> GetLogDaysBackAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether WorklogPRO refuses a log without a text. It answers such a log with 403 and no word
    /// of why, so it has to be known before.
    /// </summary>
    Task<bool> IsLogCommentRequiredAsync(CancellationToken cancellationToken = default);

    /// <summary>WorklogPRO's fields of one log: field id → value as it stores it.</summary>
    Task<Dictionary<int, string>> GetLogAttributeValuesAsync(string worklogId, CancellationToken cancellationToken = default);

    /// <summary>Writes one work log. A good answer does not prove it exists: read the issue again.</summary>
    Task AddWorklogAsync(JiraNewLog log, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes one work log for good. remaining: "auto" (Jira gives its time back to the remaining
    /// estimate), "leave", or the new remaining estimate as Jira writes it ("90m").
    /// </summary>
    Task DeleteWorklogAsync(string issueKey, string worklogId, string remaining, CancellationToken cancellationToken = default);

    /// <summary>Sets (or clears, with null) the due date of one issue.</summary>
    Task UpdateDueDateAsync(string issueKey, DateTime? dueDate, CancellationToken cancellationToken = default);

    /// <summary>Writes what the Schedule screen plans: the due date, and an estimate when the issue has none.</summary>
    Task UpdatePlanAsync(string issueKey, JiraPlanUpdate update, CancellationToken cancellationToken = default);
}
