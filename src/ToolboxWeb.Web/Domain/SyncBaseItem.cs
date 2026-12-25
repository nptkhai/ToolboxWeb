namespace ToolboxWeb.Web.Domain;

/// <summary>
/// How one item looked on both sides after the last sync that touched it (desktop only). Comparing
/// with it tells an item that is new on one side from one that was deleted on the other.
/// The two hashes may differ: each side computes its own.
/// </summary>
public class SyncBaseItem
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.SyncKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The item's SyncId, or what names a single setting (a Jira address, "me").</summary>
    public string Key { get; set; } = string.Empty;

    public string LocalHash { get; set; } = string.Empty;
    public string RemoteHash { get; set; } = string.Empty;

    public ApplicationUser? User { get; set; }
}
