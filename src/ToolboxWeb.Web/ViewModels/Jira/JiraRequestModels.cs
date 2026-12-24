namespace ToolboxWeb.Web.ViewModels.Jira;

// The Requests screen (/requests.html, Controllers/JiraRequestsController.cs). The server only
// reads; which tab an issue goes to is decided in the browser (Content/js/jira-request-rules.js),
// because the web copy keeps the Workflow catalog there only.

/// <summary>What the list needs: my subtasks, the parents they belong to and my open parents.</summary>
public sealed class JiraRequestData
{
    /// <summary>Today in the app time zone, yyyy-MM-dd.</summary>
    public string Today { get; init; } = string.Empty;

    /// <summary>Subtasks assigned to me: every open one, and the finished ones changed in the chosen days.</summary>
    public List<JiraWorkIssue> Subtasks { get; init; } = [];

    /// <summary>My open parent issues and the parents of <see cref="Subtasks"/> (anyone's, any status).</summary>
    public List<JiraWorkIssue> Parents { get; init; } = [];

    /// <summary>Keys of my open parent issues no subtask of mine was ever made for.</summary>
    public List<string> Unclaimed { get; init; } = [];

    /// <summary>
    /// Keys of my parent issues finished in the chosen days that no subtask of mine was ever made
    /// for; only when asked for.
    /// </summary>
    public List<string> Finished { get; init; } = [];

    /// <summary>One of the searches found more issues than were read.</summary>
    public bool Truncated { get; init; }

    public List<string> Warnings { get; init; } = [];
}

/// <summary>One status change from an issue's history. Status ids stay right when a status is renamed.</summary>
public sealed record JiraStatusMove(DateTime At, string FromId, string From, string ToId, string To, string By);

public sealed class JiraTimelineLog
{
    /// <summary>When the work started, in the app time zone.</summary>
    public DateTime At { get; init; }
    public string By { get; init; } = string.Empty;
    public long Seconds { get; init; }

    /// <summary>The work description as typed (Jira wiki text, not HTML).</summary>
    public string Comment { get; init; } = string.Empty;
}

/// <summary>The History tab of one issue: status changes and work logs, each oldest first.</summary>
public sealed class JiraIssueTimeline
{
    public DateTime? Created { get; init; }
    public List<JiraStatusMove> Moves { get; init; } = [];
    public List<JiraTimelineLog> Logs { get; init; } = [];
}

/// <summary>Subtasks under one parent: mine in full, other people's as a number only (owner decision 2026-12-22).</summary>
public sealed class JiraRequestSiblings
{
    public List<JiraWorkIssue> Mine { get; init; } = [];
    public int Others { get; init; }
    public int OthersDone { get; init; }
}

/// <summary>Body of POST /JiraRequests/History and /JiraRequests/Marks.</summary>
public sealed class JiraRequestHistoryRequest
{
    public List<string> Keys { get; set; } = [];
}
