using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;

namespace ToolboxWeb.Web.Services.Sync;

public sealed record SyncDeviceView(int Id, string Name, bool Connected, string? AppVersion, DateTime CreatedAtUtc, DateTime? LastSeenAtUtc, DateTime? LastSyncAtUtc, SyncRequestView? LastRequest);

public sealed record SyncRequestView(string Kind, DateTime CreatedAtUtc, string? Outcome);

/// <summary>The text a person pastes into the desktop: where the site is and the token, in one piece.</summary>
public static class SyncLinkCode
{
    private const string Prefix = "TKS1.";

    private sealed record Payload(string? U, string? T);

    public static string Write(string address, string token) =>
        Prefix + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Payload(address, token)));

    public static (string Address, string Token)? Read(string? code)
    {
        // Mail programs and chats break long lines.
        var text = string.Concat((code ?? string.Empty).Where(x => !char.IsWhiteSpace(x)));
        if (text.Length > 2000 || !text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(Base64Url.DecodeFromChars(text.AsSpan(Prefix.Length)));
            return payload is { U: { } address, T: { Length: > 0 } token } && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? (address.TrimEnd('/'), token)
                : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>IIS site: the desktops linked to an account, and what the person asks them to do.</summary>
public interface ISyncDeviceService
{
    Task<IReadOnlyList<SyncDeviceView>> ListAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Makes a link for one desktop and answers the text to paste there, the only time its token is told; null when there are too many.</summary>
    Task<string?> AddAsync(string userId, string? name, string address, CancellationToken cancellationToken = default);

    /// <summary>The desktop's token stops working at once; its name, or null when there is no such one.</summary>
    Task<string?> RemoveAsync(string userId, int id, CancellationToken cancellationToken = default);

    /// <summary>The desktop a token belongs to, or why it is refused (<see cref="SyncErrors"/>). The first computer to use a token keeps it.</summary>
    Task<(SyncDevice? Device, string? Refused)> FindAsync(string? token, string? deviceId, CancellationToken cancellationToken = default);

    /// <summary>Leaves a request for a desktop, in place of one it has not answered yet.</summary>
    Task<bool> AskAsync(string userId, int id, string kind, string? backupId, CancellationToken cancellationToken = default);
}

public sealed class SyncDeviceService(ApplicationDbContext db) : ISyncDeviceService
{
    public const int MaxDevices = 10;
    public const int MaxNameLength = 120;
    private const string TokenStart = "tks_";

    /// <summary>A link nobody used in this time stops working: the text may still sit in a clipboard.</summary>
    public static readonly TimeSpan LinkTime = TimeSpan.FromMinutes(15);

    public async Task<IReadOnlyList<SyncDeviceView>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        await DropUnusedAsync(userId, cancellationToken);
        var devices = await db.SyncDevices.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(cancellationToken);
        var requests = await db.SyncRequests.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.Id).ToListAsync(cancellationToken);
        return devices.Select(x => new SyncDeviceView(x.Id, x.Name, x.DeviceId is not null, x.AppVersion, x.CreatedAt, x.LastSeenAt, x.LastSyncAt,
            requests.FirstOrDefault(r => r.SyncDeviceId == x.Id) is { } request ? new SyncRequestView(request.Kind, request.CreatedAt, request.Outcome) : null)).ToList();
    }

    public async Task<string?> AddAsync(string userId, string? name, string address, CancellationToken cancellationToken = default)
    {
        await DropUnusedAsync(userId, cancellationToken);
        if (await db.SyncDevices.CountAsync(x => x.UserId == userId, cancellationToken) >= MaxDevices)
        {
            return null;
        }

        var token = TokenStart + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var clean = (name ?? string.Empty).Trim();
        db.SyncDevices.Add(new SyncDevice { UserId = userId, Name = clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean, TokenHash = HashOf(token) });
        await db.SaveChangesAsync(cancellationToken);
        return SyncLinkCode.Write(address, token);
    }

    public async Task<string?> RemoveAsync(string userId, int id, CancellationToken cancellationToken = default)
    {
        var device = await db.SyncDevices.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken);
        if (device is null)
        {
            return null;
        }

        db.SyncDevices.Remove(device);
        await db.SaveChangesAsync(cancellationToken);
        return device.Name;
    }

    public async Task<(SyncDevice? Device, string? Refused)> FindAsync(string? token, string? deviceId, CancellationToken cancellationToken = default)
    {
        if (token is null || token.Length > 200 || !token.StartsWith(TokenStart, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(deviceId) || deviceId.Length > 80)
        {
            return (null, SyncErrors.Token);
        }

        // Looked up by its hash: how long that takes says nothing about the token.
        var hash = HashOf(token);
        var device = await db.SyncDevices.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);
        if (device is null)
        {
            return (null, SyncErrors.Token);
        }

        var now = DateTime.UtcNow;
        if (device.DeviceId is null)
        {
            if (device.CreatedAt < now - LinkTime)
            {
                return (null, SyncErrors.Expired);
            }

            // One statement: of two computers with the same text, one gets it.
            var mine = await db.SyncDevices.Where(x => x.Id == device.Id && x.DeviceId == null)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.DeviceId, deviceId).SetProperty(d => d.LastSeenAt, now), cancellationToken);
            device.DeviceId = deviceId;
            return mine == 1 ? (device, null) : (null, SyncErrors.Token);
        }

        if (device.DeviceId != deviceId)
        {
            return (null, SyncErrors.Token);
        }

        if (device.LastSeenAt is null || device.LastSeenAt < now.AddMinutes(-1))
        {
            await db.SyncDevices.Where(x => x.Id == device.Id).ExecuteUpdateAsync(x => x.SetProperty(d => d.LastSeenAt, now), cancellationToken);
        }

        return (device, null);
    }

    public async Task<bool> AskAsync(string userId, int id, string kind, string? backupId, CancellationToken cancellationToken = default)
    {
        if (!SyncRequestKinds.IsKnown(kind) || !await db.SyncDevices.AnyAsync(x => x.UserId == userId && x.Id == id && x.DeviceId != null, cancellationToken))
        {
            return false;
        }

        await db.SyncRequests.Where(x => x.UserId == userId && x.SyncDeviceId == id && x.AnsweredAt == null).ExecuteDeleteAsync(cancellationToken);
        // Only the last ones are ever shown.
        var old = DateTime.UtcNow.AddDays(-30);
        await db.SyncRequests.Where(x => x.UserId == userId && x.CreatedAt < old).ExecuteDeleteAsync(cancellationToken);
        db.SyncRequests.Add(new SyncRequest { UserId = userId, SyncDeviceId = id, Kind = kind, BackupId = kind == SyncRequestKinds.Backup ? backupId : null });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    // 32 random bytes need no slow hash.
    public static string HashOf(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private Task DropUnusedAsync(string userId, CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow - LinkTime;
        return db.SyncDevices.Where(x => x.UserId == userId && x.DeviceId == null && x.CreatedAt < since).ExecuteDeleteAsync(cancellationToken);
    }
}
