namespace ToolboxWeb.Web.ViewModels.Jira;

// The Issue search page (/search.html, Controllers/JiraSearchController.cs).

/// <summary>Body of POST /JiraSearch/Run. No field is needed on its own; a query without any is refused.</summary>
public sealed class JiraIssueSearchRequest
{
    /// <summary>True when the person wrote JQL: only <see cref="Jql"/> counts then.</summary>
    public bool Advanced { get; set; }
    public string? Jql { get; set; }

    /// <summary>Issue keys, or words to look for in the title, the description and the comments.</summary>
    public string? Text { get; set; }
    public List<string> Projects { get; set; } = [];
    public List<string> Statuses { get; set; } = [];

    /// <summary>User names; "currentUser()" is the signed-in person, "EMPTY" nobody.</summary>
    public List<string> Assignees { get; set; } = [];
    public List<string> Reporters { get; set; } = [];
    public List<string> Types { get; set; } = [];
    public List<string> SubTaskTypes { get; set; } = [];

    /// <summary>"open", "done", or empty for both.</summary>
    public string? State { get; set; }

    /// <summary>"overdue", "today", "week", "nextweek", "none", "range" (From and To), or empty.</summary>
    public string? Due { get; set; }

    /// <summary>yyyy-MM-dd, for Due = "range"; one of them may be missing.</summary>
    public string? DueFrom { get; set; }
    public string? DueTo { get; set; }

    /// <summary>Changed in the last days; 0 for any time.</summary>
    public int UpdatedDays { get; set; }
}

public sealed class JiraIssueSearchResult
{
    public List<JiraWorkIssue> Issues { get; init; } = [];
    public int Total { get; init; }

    /// <summary>Jira has more than <see cref="Limit"/> matches; only the first ones are here.</summary>
    public bool Truncated { get; init; }
    public int Limit { get; init; }

    /// <summary>The query as it was sent, to show, copy and open in Jira.</summary>
    public string Jql { get; init; } = string.Empty;

    /// <summary>The text held issue keys, so the filters were left out.</summary>
    public bool ByKey { get; init; }

    /// <summary>The account's name in Jira: time is logged and statuses are changed on its own issues only.</summary>
    public string Me { get; init; } = string.Empty;
    public List<string> Warnings { get; init; } = [];
}
