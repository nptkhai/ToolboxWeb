namespace ToolboxWeb.Web.Domain;

/// <summary>
/// A session of an AI agent (Claude Code) in the person's work folder, as its hooks report it to the
/// desktop copy (docs/AI_WORK_PLAN.md, stage 2). Kept for 30 days. What the person typed is not
/// here: only the issue and the step a command names.
/// </summary>
public class AgentSession
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>The agent's own id of the session.</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>The folder it was started in, from the work folder on.</summary>
    public string Folder { get; set; } = string.Empty;

    /// <summary>The issue it works on now; null while nothing told which.</summary>
    public string? IssueKey { get; set; }

    /// <summary>How the issue is known: "command", "mention" or "folder"; empty without one.</summary>
    public string LinkedBy { get; set; } = string.Empty;

    /// <summary>The steps of the last command: "1,2,3", "3 confirm", "4 approve".</summary>
    public string? Steps { get; set; }

    /// <summary>One of <see cref="Infrastructure.Agents.AgentStates"/>.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>More about the state: the kind of error, the tool that waits for a permission.</summary>
    public string? Reason { get; set; }

    public DateTime StartedAt { get; set; }

    /// <summary>When the person last asked for something.</summary>
    public DateTime TurnAt { get; set; }

    public DateTime LastAt { get; set; }

    public ApplicationUser? User { get; set; }
}

/// <summary>One thing an agent did. No content of files and no output of commands, only which file and which command (masked).</summary>
public class AgentEvent
{
    public long Id { get; set; }
    public int AgentSessionId { get; set; }

    /// <summary>The issue the session worked on at that moment.</summary>
    public string? IssueKey { get; set; }

    public DateTime At { get; set; }

    /// <summary>One of <see cref="Infrastructure.Agents.AgentKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>Null while it runs, or when nothing said how it ended.</summary>
    public bool? Ok { get; set; }

    public int? DurationMs { get; set; }

    /// <summary>Joins the start and the end of a tool call.</summary>
    public string? ToolUseId { get; set; }

    public AgentSession? Session { get; set; }
}
