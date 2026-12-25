namespace ToolboxWeb.Web.Domain;

/// <summary>
/// Something the person asked a linked desktop to do from the IIS site ("Send to this computer").
/// The site cannot reach a desktop, so the desktop asks for these once a minute.
/// </summary>
public class SyncRequest
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public int SyncDeviceId { get; set; }

    /// <summary>One of <see cref="Constants.SyncRequestKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The backup to offer there, for <see cref="Constants.SyncRequestKinds.Backup"/>.</summary>
    public string? BackupId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When the desktop said what came of it.</summary>
    public DateTime? AnsweredAt { get; set; }

    /// <summary>One of <see cref="Constants.SyncOutcomes"/>; null while it waits.</summary>
    public string? Outcome { get; set; }

    public SyncDevice? SyncDevice { get; set; }
    public ApplicationUser? User { get; set; }
}
