using ToolboxWeb.Web.Enums;

namespace ToolboxWeb.Web.Domain;

public class PromptTemplate : ISyncItem
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public PromptCategory Category { get; set; } = PromptCategory.General;
    public string? Description { get; set; }
    public string? InputVariables { get; set; }
    public string? OutputFormat { get; set; }
    public string Content { get; set; } = string.Empty;
    public int UseCount { get; set; }

    /// <summary>Pinned prompts stay at the top of the list whatever the sort order.</summary>
    public bool IsPinned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }

    public Guid SyncId { get; set; } = Guid.NewGuid();
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
