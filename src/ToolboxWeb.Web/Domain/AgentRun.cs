namespace ToolboxWeb.Web.Domain;

/// <summary>
/// One run of an AI agent that the person started in Toolkit (docs/AI_WORK_PLAN.md, stage 3). What
/// the AI answered is not here; it stands in the issue's files and in the agent's own session.
/// </summary>
public class AgentRun
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string IssueKey { get; set; } = string.Empty;

    /// <summary>AgentWorkflow id: the same number is another step in another one.</summary>
    public string Workflow { get; set; } = string.Empty;

    /// <summary>"2", "3 confirm", "4 approve", "2 ask", "2b approve".</summary>
    public string Steps { get; set; } = string.Empty;

    /// <summary>The short command that was sent, as the person would have typed it.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>One of <see cref="Infrastructure.Agents.AgentRunStates"/>.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Why it did not end well: the kind of error, or "closed" when Toolkit was closed meanwhile.</summary>
    public string? Reason { get; set; }

    /// <summary>The session in Claude Code, to go on with there.</summary>
    public string SessionId { get; set; } = string.Empty;

    public DateTime QueuedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }

    /// <summary>Part of a batch: the next step follows by itself as long as nothing waits for the person (AgentIssue.TargetStep).</summary>
    public bool Follow { get; set; }

    /// <summary>Started by itself after another run, not by the person.</summary>
    public bool ByItself { get; set; }

    /// <summary>How long the run waited for answers of the person.</summary>
    public int WaitedSeconds { get; set; }

    /// <summary>What the run would cost in US dollars without a subscription, as Claude Code counts it; null when it did not say.</summary>
    public double? Cost { get; set; }

    /// <summary>What changed during the run (AgentRunReport, JSON); null while it is not known.</summary>
    public string? Report { get; set; }

    public ApplicationUser? User { get; set; }
}
