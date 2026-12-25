namespace ToolboxWeb.Web.Domain;

/// <summary>
/// One request to an AI service: numbers only. What was sent and answered is never stored.
/// </summary>
public class AiRun
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.AiFeatures"/>.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>Kept as a name too: the connection may be renamed or deleted later.</summary>
    public int? ConnectionId { get; set; }
    public string ConnectionName { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.AiConnectionKinds"/>; null for requests from before it was kept.</summary>
    public string? ConnectionKind { get; set; }

    /// <summary>The model that answered, as the service names it.</summary>
    public string Model { get; set; } = string.Empty;
    public string? IssueKey { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public int DurationMs { get; set; }

    /// <summary>"ok", "cancelled" or an <see cref="Infrastructure.Ai.AiErrorKind"/> name.</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>Hours the AI suggested and the hours the person then used, to see how good the suggestions are.</summary>
    public decimal? SuggestedHours { get; set; }
    public decimal? UsedHours { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
