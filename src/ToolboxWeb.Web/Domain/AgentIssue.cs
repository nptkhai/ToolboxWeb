namespace ToolboxWeb.Web.Domain;

/// <summary>
/// What the person chose for an issue on the AI work screen, before and besides its files: how it is
/// to be worked on, and that they are done with it. Where the work stands is never kept here; that
/// is in the issue's files (docs/knowledge/ai-work.md).
/// </summary>
public class AgentIssue
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string IssueKey { get; set; } = string.Empty;

    /// <summary>AgentWorkflow id; empty while nothing was picked. An issue that has files keeps the one it began with.</summary>
    public string Workflow { get; set; } = string.Empty;

    /// <summary>Repositories, separated by commas.</summary>
    public string Sources { get; set; } = string.Empty;

    /// <summary>A prompt of the person that goes along with the order; one that was deleted counts as none.</summary>
    public int? PromptTemplateId { get; set; }

    /// <summary>
    /// The step a batch of steps goes to (counted as in AgentWorkflow); null without one. It stays
    /// while the batch waits for the person or stopped over an error, so it can go on from there.
    /// </summary>
    public int? TargetStep { get; set; }

    /// <summary>The issue's own copies of repositories (JSON, a list of Infrastructure.Agents.IssueBranch); null without any.</summary>
    public string? Branches { get; set; }

    /// <summary>The person is done with it, however far the AI came (UTC).</summary>
    public DateTime? ClosedAt { get; set; }

    public ApplicationUser? User { get; set; }
}
