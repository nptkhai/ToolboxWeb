namespace ToolboxWeb.Web.Domain;

/// <summary>
/// A version that was replaced although somebody had changed it (SyncConflictService): kept so the
/// person can take it back.
/// </summary>
public class SyncConflict
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;

    /// <summary>What the list shows: a title, an address or a name.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>True when the version kept here is the one of this copy, not of the other side.</summary>
    public bool WasLocal { get; set; }

    /// <summary>The losing version as a backup stores it (a password in it stays encrypted).</summary>
    public string Data { get; set; } = string.Empty;

    public DateTime ChangedAtUtc { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
