using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Notes;
using ToolboxWeb.Web.Infrastructure.Storage;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Services.Backup;

/// <summary>Why a backup was made; part of its id.</summary>
public static class BackupReasons
{
    /// <summary>The person made it.</summary>
    public const string Manual = "manual";

    /// <summary>At most once a day, before a sync changes something.</summary>
    public const string Daily = "daily";

    /// <summary>Before the first sync with a linked copy.</summary>
    public const string FirstSync = "first";

    /// <summary>Before another backup was put back.</summary>
    public const string Restore = "restore";
}

/// <summary>A backup as a list shows it.</summary>
/// <param name="Counts">Items per <see cref="Constants.SyncKinds"/>.</param>
public sealed record UserBackupInfo(string Id, DateTime CreatedAtUtc, string Reason, long Size, string? AppVersion, IReadOnlyDictionary<string, int> Counts);

/// <summary>
/// Backups of one account's data, kept next to the database (<c>backups/users/&lt;user id&gt;</c>): the data
/// file of <see cref="DataTransferFile"/>, compressed. The password of a server note stays in it as the
/// database stores it, encrypted, so it can be put back on this copy; a downloaded one has none.
/// </summary>
public interface IUserBackupService
{
    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<UserBackupInfo>> ListAsync(string userId, CancellationToken cancellationToken = default);

    Task<UserBackupInfo> CreateAsync(string userId, string reason, CancellationToken cancellationToken = default);

    /// <summary>
    /// Before a sync changes something: makes one unless an automatic one from the last day is there.
    /// </summary>
    /// <param name="linkedAtUtc">Set for the first sync of a link, which always gets one of its own: when the link was made.</param>
    Task EnsureBeforeSyncAsync(string userId, DateTime? linkedAtUtc = null, CancellationToken cancellationToken = default);

    /// <summary>The items with their passwords, to put back here or to hand to a linked desktop; null when there is no such backup.</summary>
    Task<DataTransferFile?> OpenAsync(string userId, string? id, CancellationToken cancellationToken = default);

    /// <summary>The backup as a data file, without passwords.</summary>
    Task<byte[]?> DownloadAsync(string userId, string? id, CancellationToken cancellationToken = default);

    bool Delete(string userId, string? id);

    /// <summary>All of an account that is deleted.</summary>
    void DeleteAll(string userId);

    /// <summary>Puts items back after making a backup of what is there now.</summary>
    Task<RestorePreview> RestoreAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode mode, CancellationToken cancellationToken = default);
}

public sealed partial class UserBackupService(
    ISyncRecordStore records,
    IDataRestoreService restore,
    INoteSecretProtector protector,
    RuntimeStoragePaths storage,
    ApplicationDbContext db,
    AppModeInfo mode,
    DeviceFileStore device,
    ILogger<UserBackupService> logger) : IUserBackupService
{
    /// <summary>How many of the person's own, and how many automatic ones, are kept.</summary>
    public const int Kept = 10;
    private const string DataSuffix = ".json.gz";
    private const string InfoSuffix = ".info.json";
    private const string TimeFormat = "yyyyMMdd-HHmmssfff";

    private sealed record Info(string? AppVersion, Dictionary<string, int> Counts);

    public async Task<IReadOnlyList<UserBackupInfo>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        var list = new List<UserBackupInfo>();
        foreach (var file in Files(userId))
        {
            var id = Path.GetFileName(file)[..^DataSuffix.Length];
            var info = new Info(null, []);
            try
            {
                if (File.Exists(InfoPath(userId, id)))
                {
                    info = JsonSerializer.Deserialize<Info>(await File.ReadAllTextAsync(InfoPath(userId, id), cancellationToken), SyncProtocol.Json) ?? info;
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                logger.LogWarning(ex, "The description of backup {Id} could not be read.", id);
            }

            list.Add(new UserBackupInfo(id, TimeOf(id), ReasonOf(id), new FileInfo(file).Length, info.AppVersion, info.Counts ?? []));
        }

        return list;
    }

    public async Task<UserBackupInfo> CreateAsync(string userId, string reason, CancellationToken cancellationToken = default)
    {
        var items = (await records.ReadAsync(userId, cancellationToken)).Select(x => x with { Password = null, PasswordKnown = false }).ToList();
        var file = DataTransferFile.Of(items);
        var folder = Folder(userId);
        Directory.CreateDirectory(folder);

        var at = DateTime.UtcNow;
        string id;
        do
        {
            id = $"{at.ToString(TimeFormat, CultureInfo.InvariantCulture)}-{reason}";
            at = at.AddMilliseconds(1);
        }
        while (File.Exists(DataPath(userId, id)));

        // Written aside and then named: a list never shows half a backup.
        var temporary = DataPath(userId, id) + ".tmp";
        await using (var output = File.Create(temporary))
        await using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            await JsonSerializer.SerializeAsync(gzip, file, SyncProtocol.Json, cancellationToken);
        }

        var info = new Info(file.AppVersion, items.GroupBy(x => x.Kind).ToDictionary(x => x.Key, x => x.Count()));
        await File.WriteAllTextAsync(InfoPath(userId, id), JsonSerializer.Serialize(info, SyncProtocol.Json), cancellationToken);
        File.Move(temporary, DataPath(userId, id));
        Prune(userId);
        return new UserBackupInfo(id, TimeOf(id), reason, new FileInfo(DataPath(userId, id)).Length, info.AppVersion, info.Counts);
    }

    public async Task EnsureBeforeSyncAsync(string userId, DateTime? linkedAtUtc = null, CancellationToken cancellationToken = default)
    {
        // The site is asked several times during one sync, hence "is there one already" for the first one too.
        var first = linkedAtUtc is not null;
        var since = linkedAtUtc ?? DateTime.UtcNow.AddDays(-1);
        var there = Files(userId).Select(x => Path.GetFileName(x)[..^DataSuffix.Length])
            .Any(x => TimeOf(x) > since && (first ? ReasonOf(x) == BackupReasons.FirstSync : ReasonOf(x) != BackupReasons.Manual));
        if (!there)
        {
            await CreateAsync(userId, first ? BackupReasons.FirstSync : BackupReasons.Daily, cancellationToken);
        }
    }

    public async Task<DataTransferFile?> OpenAsync(string userId, string? id, CancellationToken cancellationToken = default)
    {
        if (!IsId(id) || !File.Exists(DataPath(userId, id!)))
        {
            return null;
        }

        await using var input = File.OpenRead(DataPath(userId, id!));
        await using var gzip = new GZipStream(input, CompressionMode.Decompress);
        // JsonDocument reads from a stream that cannot seek.
        var (file, error) = DataTransferFile.Read(gzip);
        if (file is null)
        {
            logger.LogWarning("Backup {Id} could not be read ({Error}).", id, error);
            return null;
        }

        file.Items = file.Items.Select(item =>
        {
            var password = string.IsNullOrEmpty(item.ProtectedPassword) ? null : protector.Unprotect(userId, item.ProtectedPassword);
            return item with { Password = password, PasswordKnown = password is not null || string.IsNullOrEmpty(item.ProtectedPassword), ProtectedPassword = null };
        }).ToList();
        return file;
    }

    public async Task<byte[]?> DownloadAsync(string userId, string? id, CancellationToken cancellationToken = default)
    {
        if (await OpenAsync(userId, id, cancellationToken) is not { } file)
        {
            return null;
        }

        file.Items = file.Items.Select(DataTransferService.WithoutPassword).ToList();
        return file.ToBytes();
    }

    public bool Delete(string userId, string? id)
    {
        if (!IsId(id) || !File.Exists(DataPath(userId, id!)))
        {
            return false;
        }

        File.Delete(DataPath(userId, id!));
        File.Delete(InfoPath(userId, id!));
        return true;
    }

    public void DeleteAll(string userId)
    {
        try
        {
            if (Directory.Exists(Folder(userId)))
            {
                Directory.Delete(Folder(userId), recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not delete the backups of a deleted account.");
        }
    }

    public async Task<RestorePreview> RestoreAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode how, CancellationToken cancellationToken = default)
    {
        await CreateAsync(userId, BackupReasons.Restore, cancellationToken);
        var done = await restore.RestoreAsync(userId, items, how, cancellationToken);
        if (how == RestoreMode.Replace && done.HasWork)
        {
            // What was put back would go to the other copy too: the next sync shows it first.
            if (mode.IsDesktop)
            {
                device.Update(file => file.Sync is null ? file : file with { Sync = file.Sync with { NeedsReview = true } });
            }
            else
            {
                await db.SyncDevices.Where(x => x.UserId == userId).ExecuteUpdateAsync(x => x.SetProperty(d => d.ReviewNext, true), cancellationToken);
            }
        }

        return done;
    }

    private void Prune(string userId)
    {
        foreach (var group in Files(userId).Select(x => Path.GetFileName(x)[..^DataSuffix.Length]).GroupBy(x => ReasonOf(x) == BackupReasons.Manual))
        {
            foreach (var id in group.Skip(Kept))
            {
                try
                {
                    Delete(userId, id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Could not delete the old backup {Id}.", id);
                }
            }
        }
    }

    // Names start with the time, so name order is age order; newest first.
    private IEnumerable<string> Files(string userId) => Directory.Exists(Folder(userId))
        ? Directory.EnumerateFiles(Folder(userId), "*" + DataSuffix)
            .Where(x => IsId(Path.GetFileName(x)[..^DataSuffix.Length]))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList()
        : [];

    private string Folder(string userId) => SafeName().IsMatch(userId)
        ? Path.Combine(storage.BackupsPath, "users", userId)
        : throw new InvalidOperationException("The user id cannot name a folder.");

    private string DataPath(string userId, string id) => Path.Combine(Folder(userId), id + DataSuffix);

    private string InfoPath(string userId, string id) => Path.Combine(Folder(userId), id + InfoSuffix);

    private static bool IsId(string? id) => id is not null && IdPattern().IsMatch(id);

    private static string ReasonOf(string id) => id[(TimeFormat.Length + 1)..];

    private static DateTime TimeOf(string id) =>
        DateTime.ParseExact(id[..TimeFormat.Length], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    [GeneratedRegex(@"^[0-9]{8}-[0-9]{9}-(manual|daily|first|restore)\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z")]
    private static partial Regex SafeName();
}
