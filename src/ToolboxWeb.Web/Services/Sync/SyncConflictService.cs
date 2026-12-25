using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Notes;

namespace ToolboxWeb.Web.Services.Sync;

public sealed record SyncConflictView(int Id, string Kind, string Title, bool WasLocal, DateTime ChangedAtUtc, DateTime CreatedAtUtc);

/// <summary>
/// Versions that were replaced although somebody had changed them: by a sync when both sides had
/// (SyncClientService), or by saving a form that was opened before a sync changed the item. Kept for
/// <see cref="SyncConflictService.Days"/> days so they can be taken back.
/// </summary>
public interface ISyncConflictService
{
    Task<IReadOnlyList<SyncConflictView>> ListAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Adds a version to the list; the caller saves.</summary>
    void Keep(string userId, SyncItem item, bool wasLocal);

    /// <summary>Keeps the item as it is stored now, before it is overwritten.</summary>
    Task KeepCurrentAsync(string userId, string kind, Guid syncId, CancellationToken cancellationToken = default);

    /// <summary>Takes a version back; the one it replaces takes its place in the list. Its title, or null.</summary>
    Task<string?> TakeBackAsync(string userId, int id, CancellationToken cancellationToken = default);

    Task<bool> DropAsync(string userId, int id, CancellationToken cancellationToken = default);

    Task PurgeAsync(string userId, CancellationToken cancellationToken = default);
}

public sealed class SyncConflictService(ApplicationDbContext db, ISyncRecordStore records, INoteSecretProtector secrets) : ISyncConflictService
{
    public const int Days = 90;

    public async Task<IReadOnlyList<SyncConflictView>> ListAsync(string userId, CancellationToken cancellationToken = default) =>
        await db.SyncConflicts.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.Id)
            .Select(x => new SyncConflictView(x.Id, x.Kind, x.Title, x.WasLocal, x.ChangedAtUtc, x.CreatedAt)).ToListAsync(cancellationToken);

    public void Keep(string userId, SyncItem item, bool wasLocal)
    {
        // The password goes into the database the way notes keep it.
        var stored = item with { ProtectedPassword = string.IsNullOrEmpty(item.Password) ? null : secrets.Protect(userId, item.Password), Password = null };
        db.SyncConflicts.Add(new SyncConflict
        {
            UserId = userId,
            Kind = item.Kind,
            Key = item.Key,
            Title = item.Title.Length > 200 ? item.Title[..200] : item.Title,
            WasLocal = wasLocal,
            Data = JsonSerializer.Serialize(stored, SyncProtocol.Json),
            ChangedAtUtc = item.ChangedAtUtc
        });
    }

    public async Task KeepCurrentAsync(string userId, string kind, Guid syncId, CancellationToken cancellationToken = default)
    {
        var id = (kind, syncId.ToString("d"));
        if ((await records.ReadAsync(userId, cancellationToken)).FirstOrDefault(x => x.Id == id) is { } item)
        {
            Keep(userId, item, wasLocal: false);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<string?> TakeBackAsync(string userId, int id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var conflict = await db.SyncConflicts.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken);
        if (conflict is null || JsonSerializer.Deserialize<SyncItem>(conflict.Data, SyncProtocol.Json) is not { } item)
        {
            return null;
        }

        var password = string.IsNullOrEmpty(item.ProtectedPassword) ? null : secrets.Unprotect(userId, item.ProtectedPassword);
        item = item with
        {
            Password = password,
            PasswordKnown = item.PasswordKnown && (password is not null || string.IsNullOrEmpty(item.ProtectedPassword)),
            ProtectedPassword = null,
            ChangedAtUtc = DateTime.UtcNow
        };
        var current = (await records.ReadAsync(userId, cancellationToken)).FirstOrDefault(x => x.Id == item.Id);
        var applied = await records.ApplyAsync(userId, SyncHasher.Local, [new SyncUpsert(item, current is null ? null : SyncHasher.Local.Hash(current))], [], [], cancellationToken);
        if (applied.Any(x => x.Status != SyncApplyStatus.Applied))
        {
            return null;
        }

        await db.SyncConflicts.Where(x => x.Id == conflict.Id).ExecuteDeleteAsync(cancellationToken);
        if (current is not null)
        {
            Keep(userId, current, wasLocal: !conflict.WasLocal);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        await records.DropOldAvatarsAsync(userId, cancellationToken);
        return conflict.Title;
    }

    public async Task<bool> DropAsync(string userId, int id, CancellationToken cancellationToken = default) =>
        await db.SyncConflicts.Where(x => x.UserId == userId && x.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;

    public Task PurgeAsync(string userId, CancellationToken cancellationToken = default)
    {
        var old = DateTime.UtcNow.AddDays(-Days);
        return db.SyncConflicts.Where(x => x.UserId == userId && x.CreatedAt < old).ExecuteDeleteAsync(cancellationToken);
    }
}

/// <summary>
/// Names what an edit form was filled with (its hidden Version field), so saving can tell that the item
/// changed since the page was opened. Not the change time: pinning moves that and is no other text.
/// </summary>
public static class FormVersion
{
    public static string Of(params object?[] fields) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields))))[..16];

    public static string Of(Note note) => Of(note.Title, note.Content, note.Tags, (int)note.Format, note.Server.Host, note.Server.Port, note.Server.Username, note.Server.Database);

    public static string Of(PromptTemplate prompt) => Of(prompt.Name, (int)prompt.Category, prompt.Description, prompt.InputVariables, prompt.OutputFormat, prompt.Content);
}
