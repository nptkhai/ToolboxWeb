namespace ToolboxWeb.Web.Domain;

/// <summary>
/// A row that can exist in several copies of Toolkit (the IIS site and desktops,
/// docs/BACKUP_SYNC.md). <see cref="Id"/> is a number of one database; <see cref="SyncId"/> names the
/// same item everywhere.
/// </summary>
public interface ISyncItem
{
    int Id { get; }

    string UserId { get; set; }

    Guid SyncId { get; set; }

    /// <summary>
    /// When its content last changed (UTC), kept by <c>ApplicationDbContext</c>. Unlike UpdatedAt it
    /// also moves when the item is pinned or reordered; counting a use does not move it.
    /// </summary>
    DateTime ChangedAtUtc { get; set; }
}
