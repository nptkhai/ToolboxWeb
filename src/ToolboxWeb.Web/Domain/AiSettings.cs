namespace ToolboxWeb.Web.Domain;

/// <summary>The user's rules for using AI (ViewModels/Ai/AiRules), stored as JSON; one row per user.</summary>
public class AiSettings
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Data { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
