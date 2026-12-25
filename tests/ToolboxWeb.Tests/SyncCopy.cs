using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Notes;
using ToolboxWeb.Web.Infrastructure.Storage;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Tests;

/// <summary>One copy of Toolkit for the sync and backup tests: a database in memory, its own encryption keys, its own folder.</summary>
internal sealed class SyncCopy : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");

    public SyncCopy(string mode)
    {
        Folder = Directory.CreateTempSubdirectory("toolkit-test-").FullName;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = mode,
            ["Desktop:DataRoot"] = Folder,
            ["Storage:DatabasePath"] = Path.Combine(Folder, "app.db"),
            ["Storage:UploadsPath"] = Path.Combine(Folder, "uploads"),
            ["Storage:DataProtectionKeysPath"] = Path.Combine(Folder, "keys")
        }).Build();
        Mode = AppModeInfo.Create(configuration, Folder);
        Storage = RuntimeStoragePaths.Create(configuration, Mode);
        Device = new DeviceFileStore(Mode, NullLogger<DeviceFileStore>.Instance);
        _sqlite.Open();
        Db = NewContext();
        Db.Database.Migrate();
        // No migration has this column: the app adds it when it starts (EnsureIdentitySchemaAsync in Program.cs).
        Db.Database.ExecuteSqlRaw("ALTER TABLE AspNetUsers ADD COLUMN AvatarUrl TEXT NULL;");
        foreach (var id in new[] { "an", "binh" })
        {
            Db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }

        Protection = new EphemeralDataProtectionProvider();
        Secrets = new NoteSecretProtector(Protection);
        Records = new SyncRecordStore(Db, Storage, Secrets, NullLogger<SyncRecordStore>.Instance);
        Restore = new DataRestoreService(Db, Records);
        Backups = new UserBackupService(Records, Restore, Secrets, Storage, Db, Mode, Device, NullLogger<UserBackupService>.Instance);
        Transfer = new DataTransferService(Records, Restore);
        Devices = new SyncDeviceService(Db);
        Log = new ActivityLogService(Db);
        Conflicts = new SyncConflictService(Db, Records, Secrets);
        Server = new SyncServerService(Db, Records, Backups, Log, new TestTexts<ToolboxWeb.Web.SharedResource>());
    }

    public string Folder { get; }
    public AppModeInfo Mode { get; }
    public RuntimeStoragePaths Storage { get; }
    public DeviceFileStore Device { get; }
    public ApplicationDbContext Db { get; }
    public IDataProtectionProvider Protection { get; }
    public NoteSecretProtector Secrets { get; }
    public SyncRecordStore Records { get; }
    public DataRestoreService Restore { get; }
    public UserBackupService Backups { get; }
    public DataTransferService Transfer { get; }
    public SyncDeviceService Devices { get; }
    public ActivityLogService Log { get; }
    public SyncConflictService Conflicts { get; }
    public SyncServerService Server { get; }

    public ApplicationDbContext NewContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);

    public SyncClientService Client(SyncCopy site, SyncLine? line = null, DeviceLicenseState license = DeviceLicenseState.Off) => new(
        Db, Records, Backups, Conflicts, new Remotes(site, line ?? new SyncLine()), Device, new License(license), Protection, new SyncGate(), Log,
        new TestTexts<ToolboxWeb.Web.SharedResource>(), NullLogger<SyncClientService>.Instance);

    /// <summary>Changes rows the way the pages do and forgets them, so the next read comes from the database.</summary>
    public async Task<T> EditAsync<T>(Func<ApplicationDbContext, Task<T>> edit)
    {
        Db.ChangeTracker.Clear();
        var value = await edit(Db);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return value;
    }

    public Task AddAsync(params object[] rows) => EditAsync(db =>
    {
        db.AddRange(rows);
        return Task.FromResult(0);
    });

    public Task<List<Note>> NotesAsync(string userId = "an") => Db.Notes.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Title).ToListAsync();

    /// <summary>The database as it is now, and a way back to it.</summary>
    public Action Remember()
    {
        var copy = new SqliteConnection("Data Source=:memory:");
        copy.Open();
        _sqlite.BackupDatabase(copy);
        return () =>
        {
            Db.ChangeTracker.Clear();
            copy.BackupDatabase(_sqlite);
            copy.Dispose();
        };
    }

    public void Dispose()
    {
        Db.Dispose();
        _sqlite.Dispose();
        Directory.Delete(Folder, recursive: true);
    }

    private sealed class License(DeviceLicenseState state) : IDeviceLicenseService
    {
        public DeviceLicenseStatus GetStatus() => new(state, null, null, null, null, null, null, null, false, null, false);
        public LicenseActionResult ApplyLicenseText(string? text) => throw new NotSupportedException();
        public Task<(LicenseActionResult Result, LicenseChange Change)> RequestActivationAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(LicenseActionResult Result, LicenseChange Change)> PollAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(LicenseActionResult Result, LicenseChange Change)> CheckNowAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Remotes(SyncCopy site, SyncLine line) : ISyncRemoteFactory
    {
        public ISyncRemote Open(string serverUrl, string token) => new Remote(site, line, token);
    }

    // The site without HTTP; everything still goes through the text both sides would send.
    private sealed class Remote(SyncCopy site, SyncLine line, string token) : ISyncRemote
    {
        private async Task<T> Call<T>(Func<SyncDevice, Task<T>> call, string name = "")
        {
            if (line.CutBefore == name)
            {
                line.CutBefore = null;
                throw new SyncRemoteException(SyncErrors.Unreachable);
            }

            var (device, refused) = await site.Devices.FindAsync(token, line.DeviceId);
            var value = await call(device ?? throw new SyncRemoteException(refused!));
            if (line.CutAfter == name)
            {
                line.CutAfter = null;
                throw new SyncRemoteException(SyncErrors.Unreachable);
            }

            return Sent(value);
        }

        private static T Sent<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SyncProtocol.Json), SyncProtocol.Json)!;

        public Task<SyncHello> HelloAsync(SyncHelloRequest request, CancellationToken cancellationToken) => Call(x => site.Server.HelloAsync(x, request, cancellationToken));
        public async Task<SyncManifest> ManifestAsync(CancellationToken cancellationToken)
        {
            var manifest = await Call(x => site.Server.ManifestAsync(x, cancellationToken));
            if (line.AfterManifest is { } then)
            {
                line.AfterManifest = null;
                await then();
            }

            return manifest;
        }

        public Task<List<SyncRemoteItem>> ItemsAsync(List<SyncKey> keys, CancellationToken cancellationToken) => Call(x => site.Server.ItemsAsync(x, keys, line.Private, cancellationToken));
        public Task<List<SyncApplied>> ApplyAsync(SyncApplyRequest request, CancellationToken cancellationToken) => Call(x => site.Server.ApplyAsync(x, Sent(request), line.Private, cancellationToken), "apply");
        public Task<SyncFinished> FinishAsync(SyncFinishRequest request, CancellationToken cancellationToken) => Call(x => site.Server.FinishAsync(x, request, cancellationToken), "finish");
        public Task<List<SyncAsked>> AskedAsync(CancellationToken cancellationToken) => Call(x => site.Server.AskedAsync(x, cancellationToken));
        public Task AnswerAsync(int requestId, SyncAnswer answer, CancellationToken cancellationToken) => Call(async x =>
        {
            await site.Server.AnswerAsync(x, requestId, answer, cancellationToken);
            return answer;
        });

        public Task<List<UserBackupInfo>> BackupsAsync(CancellationToken cancellationToken) => Call(async x => (await site.Backups.ListAsync(x.UserId, cancellationToken)).ToList());
        public Task<SyncRemoteBackup> BackupAsync(string id, CancellationToken cancellationToken) => Call(async x => await site.Server.BackupAsync(x, id, line.Private, cancellationToken) ?? throw new SyncRemoteException(SyncErrors.Gone));
        public Task UnlinkAsync(CancellationToken cancellationToken) => Call(async x => await site.Devices.RemoveAsync(x.UserId, x.Id, cancellationToken) ?? string.Empty);
        public void Dispose()
        {
        }
    }
}

/// <summary>The line between two copies, and what goes wrong on it.</summary>
internal sealed class SyncLine
{
    public string DeviceId { get; set; } = "device-1";
    public bool Private { get; set; } = true;

    /// <summary>The next call of this name never arrives…</summary>
    public string? CutBefore { get; set; }

    /// <summary>…or arrives, but its answer does not.</summary>
    public string? CutAfter { get; set; }

    /// <summary>Something that happens on the site while a sync runs.</summary>
    public Func<Task>? AfterManifest { get; set; }
}
