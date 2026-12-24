namespace ToolboxWeb.Web.Domain;

/// <summary>
/// One user's Jira work of one year, as their last sync of Statistics read it
/// (Services/JiraStatisticsService.cs): a JSON list of <c>JiraStatIssue</c>. A cache the user
/// refreshes with "Sync"; not part of the data export, and deleted with the account.
/// </summary>
public class JiraStatSnapshot
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>Jira address, lower case without a trailing slash: another server starts empty.</summary>
    public string BaseUrl { get; set; } = string.Empty;
    public int Year { get; set; }
    public string Data { get; set; } = "[]";
    public int IssueCount { get; set; }

    /// <summary>When it was read from Jira (UTC).</summary>
    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
