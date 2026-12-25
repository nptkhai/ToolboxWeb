using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Storage;

namespace ToolboxWeb.Web.Services.Backup;

/// <summary>Section <c>Backup</c> of the settings: the backup of the whole IIS site.</summary>
public sealed class BackupOptions
{
    /// <summary>How old the newest backup may get; 0 turns it off.</summary>
    public double EveryHours { get; set; } = 24;

    public int Keep { get; set; } = 14;

    /// <summary>Where they go; empty for <c>system</c> in the backups folder next to the database.</summary>
    public string? Path { get; set; }
}

/// <summary>
/// IIS site only: a zip of the database, the uploads and the Data Protection keys, for the day the
/// server is lost (docs/BACKUP_SYNC.md, tools/backup/restore-server.ps1). It holds everybody's data and the
/// keys to their saved passwords, so no page lists or serves it. An application pool sleeps when nobody
/// uses the site: instead of a fixed hour, it looks whether one is due at start and every half hour.
/// </summary>
public sealed class SystemBackupService(RuntimeStoragePaths storage, IOptions<BackupOptions> options, ILogger<SystemBackupService> logger) : BackgroundService
{
    public const string Prefix = "toolkit-server-";
    private const string TimeFormat = "yyyyMMdd-HHmmss";
    private static readonly TimeSpan Look = TimeSpan.FromMinutes(30);

    public string Folder => string.IsNullOrWhiteSpace(options.Value.Path)
        ? Path.Combine(storage.BackupsPath, "system")
        : Path.GetFullPath(options.Value.Path);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.EveryHours <= 0)
        {
            return;
        }

        // Not while the first visitors wait for the site to start.
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunIfDueAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The backup of the site failed; it is tried again in half an hour.");
            }

            await Task.Delay(Look, stoppingToken);
        }
    }

    /// <summary>Makes a backup when the newest one is too old; the file, or null when none was due.</summary>
    public async Task<string?> RunIfDueAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Folder);
        // While IIS replaces a process, the old and the new one run side by side for a moment.
        FileStream turn;
        try
        {
            turn = new FileStream(Path.Combine(Folder, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            // The other one is at it.
            return null;
        }

        await using (turn)
        {
            var newest = Backups().Select(TimeOf).FirstOrDefault();
            if (newest is { } last && last > nowUtc.AddHours(-options.Value.EveryHours) && last <= nowUtc)
            {
                return null;
            }

            return await CreateAsync(nowUtc, cancellationToken);
        }
    }

    private async Task<string> CreateAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var target = Path.Combine(Folder, $"{Prefix}{nowUtc.ToString(TimeFormat, CultureInfo.InvariantCulture)}.zip");
        var copy = target + ".db.tmp";
        var archive = target + ".tmp";
        try
        {
            await DatabaseBackup.CopyAsync(storage.DatabasePath, copy, cancellationToken);
            var migration = await CheckAsync(copy, cancellationToken);
            await using (var output = File.Create(archive))
            await using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                await AddAsync(zip, copy, "app.db", cancellationToken);
                await AddFolderAsync(zip, storage.UploadsPath, "uploads", cancellationToken);
                await AddFolderAsync(zip, storage.DataProtectionKeysPath, "keys", cancellationToken);
                await using var about = await zip.CreateEntry("backup.json").OpenAsync(cancellationToken);
                await JsonSerializer.SerializeAsync(about, new { format = "toolkit.server-backup", version = 1, createdAtUtc = nowUtc, appVersion = AppVersion.Version, migration }, cancellationToken: cancellationToken);
            }

            File.Move(archive, target, overwrite: true);
            logger.LogWarning("Backed up the site to {Backup}.", target);
            foreach (var old in Backups().Skip(Math.Max(1, options.Value.Keep)))
            {
                File.Delete(old);
            }

            return target;
        }
        finally
        {
            foreach (var left in new[] { copy, copy + "-wal", copy + "-shm", archive })
            {
                File.Delete(left);
            }
        }
    }

    // A backup of a damaged database would push the good ones out.
    private static async Task<string?> CheckAsync(string database, CancellationToken cancellationToken)
    {
        // Not read-only: closing a connection that may write folds the write-ahead log back into the file and removes it.
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check(1);";
        if (await command.ExecuteScalarAsync(cancellationToken) is not "ok")
        {
            throw new InvalidOperationException("The database failed its check (PRAGMA quick_check); the older backups are kept.");
        }

        command.CommandText = "SELECT max(\"MigrationId\") FROM \"__EFMigrationsHistory\";";
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    private static async Task AddFolderAsync(ZipArchive zip, string folder, string name, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            await AddAsync(zip, file, name + "/" + Path.GetRelativePath(folder, file).Replace('\\', '/'), cancellationToken);
        }
    }

    private static async Task AddAsync(ZipArchive zip, string file, string name, CancellationToken cancellationToken)
    {
        // Another request may be writing an upload or a key right now.
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await using var entry = await zip.CreateEntry(name, CompressionLevel.Optimal).OpenAsync(cancellationToken);
        await input.CopyToAsync(entry, cancellationToken);
    }

    private IEnumerable<string> Backups() => Directory.EnumerateFiles(Folder, Prefix + "*.zip")
        .Where(x => TimeOf(x) is not null)
        .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();

    private static DateTime? TimeOf(string file) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file)[Prefix.Length..], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
}
