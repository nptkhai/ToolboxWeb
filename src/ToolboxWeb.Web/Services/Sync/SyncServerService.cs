using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Backup;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>
/// IIS site: answers a linked desktop (SyncApiController). Every call is about the account the desktop
/// is linked to, and nothing else.
/// </summary>
public interface ISyncServerService
{
    Task<SyncHello> HelloAsync(SyncDevice device, SyncHelloRequest request, CancellationToken cancellationToken = default);
    Task<SyncManifest> ManifestAsync(SyncDevice device, CancellationToken cancellationToken = default);

    /// <param name="withPasswords">False when the connection is not safe enough for them.</param>
    Task<List<SyncRemoteItem>> ItemsAsync(SyncDevice device, IReadOnlyCollection<SyncKey> keys, bool withPasswords, CancellationToken cancellationToken = default);
    Task<List<SyncApplied>> ApplyAsync(SyncDevice device, SyncApplyRequest request, bool withPasswords, CancellationToken cancellationToken = default);
    Task<SyncFinished> FinishAsync(SyncDevice device, SyncFinishRequest request, CancellationToken cancellationToken = default);
    Task<List<SyncAsked>> AskedAsync(SyncDevice device, CancellationToken cancellationToken = default);
    Task AnswerAsync(SyncDevice device, int requestId, SyncAnswer answer, CancellationToken cancellationToken = default);
    Task<SyncRemoteBackup?> BackupAsync(SyncDevice device, string id, bool withPasswords, CancellationToken cancellationToken = default);
}

public sealed class SyncServerService(
    ApplicationDbContext db,
    ISyncRecordStore records,
    IUserBackupService backups,
    IActivityLogService activityLog,
    IStringLocalizer<SharedResource> localizer) : ISyncServerService
{
    public async Task<SyncHello> HelloAsync(SyncDevice device, SyncHelloRequest request, CancellationToken cancellationToken = default)
    {
        var name = Clip(request.MachineName, SyncDeviceService.MaxNameLength);
        var version = Clip(request.AppVersion, 40);
        await db.SyncDevices.Where(x => x.Id == device.Id).ExecuteUpdateAsync(x => x
            .SetProperty(d => d.Name, d => d.Name == "" && name != null ? name : d.Name)
            .SetProperty(d => d.AppVersion, version), cancellationToken);
        var user = await db.Users.AsNoTracking().Where(x => x.Id == device.UserId).Select(x => new { x.JiraDisplayName, x.JiraUsername, x.Email, x.UserName }).FirstOrDefaultAsync(cancellationToken);
        var fresh = await FreshAsync(device, cancellationToken);
        return new SyncHello(user?.JiraDisplayName ?? user?.JiraUsername ?? user?.Email ?? user?.UserName, AppVersion.Version, fresh.Counter, fresh.ReviewNext);
    }

    public async Task<SyncManifest> ManifestAsync(SyncDevice device, CancellationToken cancellationToken = default)
    {
        var hasher = SyncHasher.ForToken(device.TokenHash);
        var fresh = await FreshAsync(device, cancellationToken);
        var items = await records.ReadAsync(device.UserId, cancellationToken);
        return new SyncManifest(DateTime.UtcNow, fresh.Counter, fresh.ReviewNext, items.Select(hasher.Mark).ToList());
    }

    public async Task<List<SyncRemoteItem>> ItemsAsync(SyncDevice device, IReadOnlyCollection<SyncKey> keys, bool withPasswords, CancellationToken cancellationToken = default)
    {
        var hasher = SyncHasher.ForToken(device.TokenHash);
        var wanted = keys.Select(x => (x.Kind, x.Key)).ToHashSet();
        return (await records.ReadAsync(device.UserId, cancellationToken))
            .Where(x => wanted.Contains(x.Id))
            .Select(x => new SyncRemoteItem(Outgoing(x, withPasswords), hasher.Hash(x)))
            .ToList();
    }

    public async Task<List<SyncApplied>> ApplyAsync(SyncDevice device, SyncApplyRequest request, bool withPasswords, CancellationToken cancellationToken = default)
    {
        var fresh = await FreshAsync(device, cancellationToken);
        await backups.EnsureBeforeSyncAsync(device.UserId, fresh.Counter == 0 ? fresh.CreatedAt : null, cancellationToken);
        var upserts = (request.Upserts ?? []).Where(x => x?.Item is not null).Select(x => withPasswords ? x : x with { Item = DataTransferService.WithoutPassword(x.Item) }).ToList();
        var applied = await records.ApplyAsync(device.UserId, SyncHasher.ForToken(device.TokenHash), upserts, request.Deletes ?? [], request.Counts ?? [], cancellationToken);
        await records.DropOldAvatarsAsync(device.UserId, cancellationToken);
        return applied;
    }

    public async Task<SyncFinished> FinishAsync(SyncDevice device, SyncFinishRequest request, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await db.SyncDevices.Where(x => x.Id == device.Id).ExecuteUpdateAsync(x => x
            .SetProperty(d => d.Counter, d => d.Counter + 1)
            .SetProperty(d => d.ReviewNext, false)
            .SetProperty(d => d.LastSyncAt, now), cancellationToken);
        var fresh = await FreshAsync(device, cancellationToken);
        if (request.Sent + request.Received + request.Deleted > 0)
        {
            await activityLog.LogAsync(device.UserId, ActivityActionType.Update, ActivityEntityType.DataSync, null,
                localizer["ActivityLog.SyncedWithDevice", fresh.Name, request.Sent, request.Received, request.Deleted].Value);
        }

        return new SyncFinished(fresh.Counter);
    }

    public async Task<List<SyncAsked>> AskedAsync(SyncDevice device, CancellationToken cancellationToken = default)
    {
        // Asked for days ago and never fetched: the person has long moved on.
        var since = DateTime.UtcNow.AddDays(-7);
        return await db.SyncRequests.AsNoTracking()
            .Where(x => x.SyncDeviceId == device.Id && x.AnsweredAt == null && x.CreatedAt > since)
            .OrderBy(x => x.Id)
            .Select(x => new SyncAsked(x.Id, x.Kind, x.BackupId, x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task AnswerAsync(SyncDevice device, int requestId, SyncAnswer answer, CancellationToken cancellationToken = default)
    {
        if (!SyncOutcomes.IsKnown(answer.Outcome))
        {
            return;
        }

        var now = DateTime.UtcNow;
        await db.SyncRequests.Where(x => x.SyncDeviceId == device.Id && x.Id == requestId)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.AnsweredAt, now).SetProperty(r => r.Outcome, answer.Outcome), cancellationToken);
    }

    public async Task<SyncRemoteBackup?> BackupAsync(SyncDevice device, string id, bool withPasswords, CancellationToken cancellationToken = default) =>
        await backups.OpenAsync(device.UserId, id, cancellationToken) is { } file
            ? new SyncRemoteBackup(id, file.ExportedAtUtc, file.Items.Select(x => Outgoing(x, withPasswords)).ToList())
            : null;

    // The encrypted form is of no use to anyone else; the plain one only goes over a safe connection.
    private static SyncItem Outgoing(SyncItem item, bool withPasswords) =>
        withPasswords ? item with { ProtectedPassword = null } : DataTransferService.WithoutPassword(item);

    private Task<SyncDevice> FreshAsync(SyncDevice device, CancellationToken cancellationToken) =>
        db.SyncDevices.AsNoTracking().FirstAsync(x => x.Id == device.Id, cancellationToken);

    private static string? Clip(string? text, int length)
    {
        var clean = text?.Trim();
        return string.IsNullOrEmpty(clean) ? null : clean.Length > length ? clean[..length] : clean;
    }
}
