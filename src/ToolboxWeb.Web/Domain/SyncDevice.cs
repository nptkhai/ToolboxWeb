namespace ToolboxWeb.Web.Domain;

/// <summary>
/// A desktop linked to an account of the IIS site (Services/Sync/SyncDeviceService.cs). Its token is
/// shown once and kept only as a hash. Used by the site only; deleted with the account.
/// </summary>
public class SyncDevice
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>The name the person gave it, then the computer's own name once it connects.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>SHA-256 of the token, in hex.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The device id of the desktop that used the token first; no other one may use it after that.</summary>
    public string? DeviceId { get; set; }

    public string? AppVersion { get; set; }

    /// <summary>
    /// Finished syncs. The desktop remembers it too: a lower number here means this database was
    /// put back from an older copy, so items missing from it were not deleted by anyone.
    /// </summary>
    public long Counter { get; set; }

    /// <summary>The account's data was replaced from a backup: the next sync is shown before it runs.</summary>
    public bool ReviewNext { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenAt { get; set; }
    public DateTime? LastSyncAt { get; set; }

    public ApplicationUser? User { get; set; }
}
