using ToolboxWeb.Web.Services.Backup;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>What a desktop tells about itself when it connects.</summary>
public sealed record SyncHelloRequest(string? MachineName, string? AppVersion);

/// <param name="Counter">Finished syncs with this desktop (Domain/SyncDevice.Counter).</param>
/// <param name="Review">The account was put back from a backup since: show the next sync first.</param>
public sealed record SyncHello(string? Account, string? AppVersion, long Counter, bool Review);

/// <summary>Everything the account has on the site, without the content.</summary>
/// <param name="TimeUtc">The site's clock.</param>
public sealed record SyncManifest(DateTime TimeUtc, long Counter, bool Review, List<SyncMark> Marks);

public sealed record SyncKey(string Kind, string Key);

/// <param name="Hash">As the site computes it.</param>
public sealed record SyncRemoteItem(SyncItem Item, string Hash);

public sealed record SyncApplyRequest(List<SyncUpsert> Upserts, List<SyncDelete> Deletes, List<SyncCount> Counts);

/// <summary>What the finished sync changed, for the site's activity log.</summary>
public sealed record SyncFinishRequest(int Sent, int Received, int Deleted);

public sealed record SyncFinished(long Counter);

/// <summary>Something the person asked for on the site.</summary>
public sealed record SyncAsked(int Id, string Kind, string? BackupId, DateTime CreatedAtUtc);

public sealed record SyncAnswer(string Outcome);

public sealed record SyncRemoteBackup(string Id, DateTime CreatedAtUtc, List<SyncItem> Items);

/// <summary>Why a sync did not happen; the page has a text for each (Sync.Error.*). The site answers the first five.</summary>
public static class SyncErrors
{
    /// <summary>The address is not a Toolkit site that syncs.</summary>
    public const string Off = "off";

    /// <summary>The data would travel unencrypted between two computers.</summary>
    public const string Insecure = "insecure";

    /// <summary>The token is wrong, was removed on the site, or belongs to another computer.</summary>
    public const string Token = "token";

    /// <summary>The link was not used in time.</summary>
    public const string Expired = "expired";

    /// <summary>The two copies speak different versions.</summary>
    public const string Version = "version";

    public const string TooMany = "toomany";
    public const string Unreachable = "unreachable";
    public const string Failed = "failed";
    public const string NotLinked = "notlinked";
    public const string BadCode = "badcode";
    public const string License = "license";

    /// <summary>Another sync is running.</summary>
    public const string Busy = "busy";
    public const string Gone = "gone";
}

/// <summary>The site as the desktop sees it (Infrastructure/Sync/SyncApiClient.cs).</summary>
public interface ISyncRemote : IDisposable
{
    Task<SyncHello> HelloAsync(SyncHelloRequest request, CancellationToken cancellationToken);
    Task<SyncManifest> ManifestAsync(CancellationToken cancellationToken);
    Task<List<SyncRemoteItem>> ItemsAsync(List<SyncKey> keys, CancellationToken cancellationToken);
    Task<List<SyncApplied>> ApplyAsync(SyncApplyRequest request, CancellationToken cancellationToken);
    Task<SyncFinished> FinishAsync(SyncFinishRequest request, CancellationToken cancellationToken);
    Task<List<SyncAsked>> AskedAsync(CancellationToken cancellationToken);
    Task AnswerAsync(int requestId, SyncAnswer answer, CancellationToken cancellationToken);
    Task<List<UserBackupInfo>> BackupsAsync(CancellationToken cancellationToken);
    Task<SyncRemoteBackup> BackupAsync(string id, CancellationToken cancellationToken);

    /// <summary>The site forgets this desktop.</summary>
    Task UnlinkAsync(CancellationToken cancellationToken);
}

public interface ISyncRemoteFactory
{
    ISyncRemote Open(string serverUrl, string token);
}

/// <summary>The site refused, could not be reached or answered something else.</summary>
public sealed class SyncRemoteException(string code, Exception? inner = null) : Exception($"Sync failed: {code}.", inner)
{
    /// <summary>One of <see cref="SyncErrors"/>.</summary>
    public string Code { get; } = code;
}
