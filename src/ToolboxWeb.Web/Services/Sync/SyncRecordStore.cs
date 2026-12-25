using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Notes;
using ToolboxWeb.Web.Infrastructure.Storage;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>
/// Reads one account's data as <see cref="SyncItem"/>s and writes such items back: the one place
/// that knows how each kind is stored, for syncing (both sides), backups and the data file.
/// </summary>
public interface ISyncRecordStore
{
    /// <summary>Everything the account has, groups and to-dos before what points at them.</summary>
    Task<List<SyncItem>> ReadAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes items, each only when this side still looks the way the sender saw it. All or nothing
    /// as far as errors go; answers what became of every item. Joins the caller's transaction.
    /// </summary>
    Task<List<SyncApplied>> ApplyAsync(string userId, SyncHasher hasher, IReadOnlyList<SyncUpsert> upserts, IReadOnlyList<SyncDelete> deletes,
        IReadOnlyList<SyncCount> counts, CancellationToken cancellationToken = default);

    /// <summary>Gives items of this copy the key the other copy knows them by.</summary>
    Task RenameAsync(string userId, IReadOnlyDictionary<(string Kind, string Key), string> keys, CancellationToken cancellationToken = default);

    /// <summary>Deletes profile photos nothing points at any more. After the transaction that replaced them.</summary>
    Task DropOldAvatarsAsync(string userId, CancellationToken cancellationToken = default);
}

public sealed class SyncRecordStore(ApplicationDbContext db, RuntimeStoragePaths storage, INoteSecretProtector protector, ILogger<SyncRecordStore> logger) : ISyncRecordStore
{
    /// <summary>The activity log is only carried this far back.</summary>
    public const int ActivityDays = 90;
    private const int MaxAvatarBytes = 5 * 1024 * 1024;

    // As AiConnectionService and JiraCatalogService store them.
    private static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> AvatarExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp" };

    public async Task<List<SyncItem>> ReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var items = new List<SyncItem>();

        var notes = await db.Notes.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.ParentId != null).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var noteKeys = notes.ToDictionary(x => x.Id, x => KeyOf(x.SyncId));
        foreach (var note in notes)
        {
            var password = note.Server.ProtectedPassword is { Length: > 0 } secret ? protector.Unprotect(userId, secret) : null;
            items.Add(new SyncItem
            {
                Kind = SyncKinds.Note,
                Key = noteKeys[note.Id],
                ChangedAtUtc = note.ChangedAtUtc,
                Password = password,
                PasswordKnown = password is not null || string.IsNullOrEmpty(note.Server.ProtectedPassword),
                ProtectedPassword = note.Server.ProtectedPassword,
                Note = new NoteContent(note.ParentId is { } parent ? noteKeys.GetValueOrDefault(parent) : null, note.Title, note.Content, note.Tags, note.IsPinned, note.Format,
                    note.Server.Host, note.Server.Port, note.Server.Username, note.Server.Database, note.CreatedAt, note.UpdatedAt)
            });
        }

        var todos = await db.ChecklistItems.AsNoTracking().Where(x => x.UserId == userId && x.DeletedAt == null).OrderBy(x => x.Id).ToListAsync(cancellationToken);
        var todoKeys = todos.ToDictionary(x => x.Id, x => KeyOf(x.SyncId));
        items.AddRange(todos.Select(x => new SyncItem
        {
            Kind = SyncKinds.Todo,
            Key = todoKeys[x.Id],
            ChangedAtUtc = x.ChangedAtUtc,
            Todo = new TodoContent(x.Title, x.Description, x.Status, x.Priority, x.DueDate, x.CompletedAt, x.CreatedAt)
        }));

        items.AddRange((await db.FocusSessions.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(cancellationToken)).Select(x => new SyncItem
        {
            Kind = SyncKinds.Focus,
            Key = KeyOf(x.SyncId),
            ChangedAtUtc = x.ChangedAtUtc,
            // A deleted to-do counts as none, on the side that already forgot it as on the one that did not.
            Focus = new FocusContent(x.DurationMinutes, x.StartedAt, x.CompletedAt, x.Note, x.ChecklistItemId is { } todo ? todoKeys.GetValueOrDefault(todo) : null)
        }));

        items.AddRange((await db.QuickLinks.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(cancellationToken)).Select(x => new SyncItem
        {
            Kind = SyncKinds.Link,
            Key = KeyOf(x.SyncId),
            ChangedAtUtc = x.ChangedAtUtc,
            Count = x.OpenCount,
            LastUsedAt = x.LastOpenedAt,
            Link = new LinkContent(x.Title, x.Url, x.GroupName, x.SortOrder, x.IsPinned, x.CreatedAt)
        }));

        items.AddRange((await db.PromptTemplates.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(cancellationToken)).Select(x => new SyncItem
        {
            Kind = SyncKinds.Prompt,
            Key = KeyOf(x.SyncId),
            ChangedAtUtc = x.ChangedAtUtc,
            Count = x.UseCount,
            LastUsedAt = x.LastUsedAt,
            Prompt = new PromptContent(x.Name, x.Category, x.Description, x.InputVariables, x.OutputFormat, x.Content, x.IsPinned, x.CreatedAt, x.UpdatedAt)
        }));

        if (await ReadAvatarAsync(userId, cancellationToken) is { } avatar)
        {
            items.Add(avatar);
        }

        foreach (var row in await db.JiraCatalogs.AsNoTracking().Where(x => x.UserId == userId && x.Kind == JiraCatalogKinds.Settings).ToListAsync(cancellationToken))
        {
            if (Parse<JiraCatalogSettings>(row.Data) is { } settings)
            {
                items.Add(new SyncItem { Kind = SyncKinds.JiraSettings, Key = row.BaseUrl, ChangedAtUtc = row.SyncedAt, Jira = settings });
            }
        }

        if (await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken) is { } ai && Parse<AiRules>(ai.Data) is { } rules)
        {
            items.Add(new SyncItem
            {
                Kind = SyncKinds.AiRules,
                Key = SyncItem.Me,
                ChangedAtUtc = ai.UpdatedAt,
                Ai = new AiRulesContent((rules.BlockedProjects ?? []).Order(StringComparer.Ordinal).ToList(), rules.DailyLimit, rules.MaxParallel, rules.AssistantAuto)
            });
        }

        var from = DateTime.UtcNow.AddDays(-ActivityDays);
        items.AddRange((await db.ActivityLogs.AsNoTracking()
            .Where(x => x.UserId == userId && x.CreatedAt >= from && x.EntityType != ActivityEntityType.DataSync)
            .OrderBy(x => x.Id).ToListAsync(cancellationToken)).Select(x => new SyncItem
            {
                Kind = SyncKinds.Activity,
                Key = KeyOf(x.SyncId),
                ChangedAtUtc = x.CreatedAt,
                // A number is a row of this database and means nothing in another; a Jira key does.
                Activity = new ActivityContent(x.ActionType, x.EntityType, int.TryParse(x.EntityId, CultureInfo.InvariantCulture, out _) ? null : x.EntityId, x.Summary, x.CreatedAt)
            }));

        return items;
    }

    public async Task<List<SyncApplied>> ApplyAsync(string userId, SyncHasher hasher, IReadOnlyList<SyncUpsert> upserts, IReadOnlyList<SyncDelete> deletes,
        IReadOnlyList<SyncCount> counts, CancellationToken cancellationToken = default)
    {
        // Taking the write lock before looking: nothing can change between the check and the write.
        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        db.ChangeTracker.Clear();
        var before = (await ReadAsync(userId, cancellationToken)).ToDictionary(x => x.Id, hasher.Hash);
        var status = new Dictionary<(string Kind, string Key), SyncApplyStatus>();

        var accepted = new List<SyncItem>();
        foreach (var (item, expected) in upserts.OrderBy(x => Order(x.Item)))
        {
            var now = before.GetValueOrDefault(item.Id);
            if (!IsValid(item))
            {
                status[item.Id] = SyncApplyStatus.Rejected;
            }
            else if (now == expected)
            {
                accepted.Add(item);
                status[item.Id] = SyncApplyStatus.Applied;
            }
            else
            {
                // The same content already: a sync that was cut off after writing here.
                status[item.Id] = now == hasher.Hash(item) ? SyncApplyStatus.Applied : SyncApplyStatus.Stale;
            }
        }

        var gone = new HashSet<(string Kind, string Key)>();
        foreach (var delete in deletes)
        {
            var now = before.GetValueOrDefault((delete.Kind, delete.Key));
            var ok = now is null || (now == delete.Expected && !SyncKinds.NeverDeleted(delete.Kind));
            status[(delete.Kind, delete.Key)] = ok ? SyncApplyStatus.Applied : SyncApplyStatus.Stale;
            if (ok && now is not null)
            {
                gone.Add((delete.Kind, delete.Key));
            }
        }

        db.KeepChangeTimes = true;
        try
        {
            await WriteNotesAsync(userId, accepted, gone, status, cancellationToken);
            await WriteTodosAsync(userId, accepted, gone, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await WriteFocusAsync(userId, accepted, gone, cancellationToken);
            await WriteLinksAsync(userId, accepted, gone, counts, cancellationToken);
            await WritePromptsAsync(userId, accepted, gone, counts, cancellationToken);
            await WriteAvatarAsync(userId, accepted, gone, cancellationToken);
            await WriteJiraAsync(userId, accepted, cancellationToken);
            await WriteAiAsync(userId, accepted, cancellationToken);
            await WriteActivityAsync(userId, accepted, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.KeepChangeTimes = false;
        }

        db.ChangeTracker.Clear();
        var after = (await ReadAsync(userId, cancellationToken)).ToDictionary(x => x.Id, hasher.Hash);
        if (own is not null)
        {
            await own.CommitAsync(cancellationToken);
        }

        return status.Select(x => new SyncApplied(x.Key.Kind, x.Key.Key, x.Value, after.GetValueOrDefault(x.Key))).ToList();
    }

    public async Task RenameAsync(string userId, IReadOnlyDictionary<(string Kind, string Key), string> keys, CancellationToken cancellationToken = default)
    {
        if (keys.Count == 0)
        {
            return;
        }

        db.KeepChangeTimes = true;
        try
        {
            await Rename(db.Notes, SyncKinds.Note);
            await Rename(db.ChecklistItems, SyncKinds.Todo);
            await Rename(db.FocusSessions, SyncKinds.Focus);
            await Rename(db.QuickLinks, SyncKinds.Link);
            await Rename(db.PromptTemplates, SyncKinds.Prompt);
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.KeepChangeTimes = false;
        }

        async Task Rename<T>(DbSet<T> set, string kind) where T : class, ISyncItem
        {
            if (!keys.Keys.Any(x => x.Kind == kind))
            {
                return;
            }

            var rows = await set.Where(x => x.UserId == userId).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                if (keys.TryGetValue((kind, KeyOf(row.SyncId)), out var key) && Guid.TryParse(key, out var id) && rows.All(x => x.SyncId != id))
                {
                    row.SyncId = id;
                }
            }
        }
    }

    public async Task DropOldAvatarsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var folder = AvatarFolder(userId);
        if (!Directory.Exists(folder))
        {
            return;
        }

        var current = Path.GetFileName(await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.AvatarUrl).FirstOrDefaultAsync(cancellationToken));
        foreach (var file in Directory.EnumerateFiles(folder, "avatar-*").Where(x => !string.Equals(Path.GetFileName(x), current, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not delete an old profile photo.");
            }
        }
    }

    private static string KeyOf(Guid id) => id.ToString("d", CultureInfo.InvariantCulture);

    // Groups before their sub-notes; the rest in the order of the kinds.
    private static int Order(SyncItem item) => item.ParentKey is null ? 0 : 1;

    /// <summary>What comes from another computer is checked like anything typed in: it is shown, opened and stored here.</summary>
    private static bool IsValid(SyncItem item)
    {
        var ok = item.Kind switch
        {
            SyncKinds.Note => item.Note is { Title: not null, Content: not null } note && Enum.IsDefined(note.Format) && note.Parent != item.Key,
            SyncKinds.Todo => item.Todo is { Title: not null } todo && Enum.IsDefined(todo.Status) && Enum.IsDefined(todo.Priority),
            SyncKinds.Focus => item.Focus is { DurationMinutes: > 0 },
            // Never a javascript: address, whatever the other side holds.
            SyncKinds.Link => item.Link is { Title: not null } link && QuickLinkUrl.Normalize(link.Url) is not null,
            SyncKinds.Prompt => item.Prompt is { Name: not null, Content: not null } prompt && Enum.IsDefined(prompt.Category),
            SyncKinds.Avatar => item.Avatar is { } avatar && AvatarExtensions.Contains(avatar.Extension ?? string.Empty) && avatar.Base64 is { Length: > 0 and <= MaxAvatarBytes / 3 * 4 + 8 },
            SyncKinds.JiraSettings => item.Jira is not null && Uri.TryCreate(item.Key, UriKind.Absolute, out _) && item.Key == JiraCatalogService.NormalizeBaseUrl(item.Key),
            SyncKinds.AiRules => item.Ai is { BlockedProjects: not null },
            SyncKinds.Activity => item.Activity is { Summary: not null } activity && Enum.IsDefined(activity.Action) && Enum.IsDefined(activity.Entity) && activity.Entity != ActivityEntityType.DataSync,
            _ => false
        };
        return ok && (item.Kind switch
        {
            SyncKinds.Avatar or SyncKinds.AiRules => item.Key == SyncItem.Me,
            SyncKinds.JiraSettings => item.Key.Length <= 300,
            _ => Guid.TryParseExact(item.Key, "d", out var id) && KeyOf(id) == item.Key
        });
    }

    private static string? Clip(string? text, int length) => text is not null && text.Length > length ? text[..length] : text;

    private static IEnumerable<(Guid Id, SyncItem Item)> Of(IEnumerable<SyncItem> items, string kind) =>
        items.Where(x => x.Kind == kind).Select(x => (Guid.Parse(x.Key), x));

    private static bool IsGone(ISyncItem row, string kind, HashSet<(string Kind, string Key)> gone) => gone.Contains((kind, KeyOf(row.SyncId)));

    private static T RowFor<T>(DbSet<T> set, Dictionary<Guid, T> rows, Guid id, SyncItem item, string userId) where T : class, ISyncItem, new()
    {
        if (!rows.TryGetValue(id, out var row))
        {
            rows[id] = row = new T { UserId = userId, SyncId = id };
            set.Add(row);
        }

        row.ChangedAtUtc = item.ChangedAtUtc;
        return row;
    }

    private async Task WriteNotesAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone,
        Dictionary<(string Kind, string Key), SyncApplyStatus> status, CancellationToken cancellationToken)
    {
        if (accepted.All(x => x.Kind != SyncKinds.Note) && gone.All(x => x.Kind != SyncKinds.Note))
        {
            return;
        }

        var rows = await db.Notes.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.SyncId, cancellationToken);
        foreach (var (id, item) in Of(accepted, SyncKinds.Note))
        {
            var content = item.Note!;
            var note = RowFor(db.Notes, rows, id, item, userId);
            // One level only: a group cannot sit in another group, and a note with sub-notes stays on top.
            var parent = content.Parent is not null && Guid.TryParse(content.Parent, out var parentId) && rows.TryGetValue(parentId, out var group)
                && group.Parent is null && group.ParentId is null && rows.Values.All(x => x.ParentId != note.Id || note.Id == 0) ? group : null;
            note.Parent = parent;
            note.ParentId = parent is { Id: > 0 } ? parent.Id : null;
            note.Title = Clip(content.Title, 160)!;
            note.Content = content.Content;
            note.Tags = Clip(content.Tags, 250);
            note.IsPinned = content.IsPinned;
            note.Format = content.Format;
            note.CreatedAt = content.CreatedAt;
            note.UpdatedAt = content.UpdatedAt;
            note.Server.Host = Clip(content.Host, 200);
            note.Server.Port = content.Port;
            note.Server.Username = Clip(content.Username, 128);
            note.Server.Database = Clip(content.Database, 128);
            if (item.PasswordKnown)
            {
                note.Server.ProtectedPassword = string.IsNullOrEmpty(item.Password) ? null : protector.Protect(userId, item.Password);
            }
        }

        // A group goes only when everything in it goes too: a sub-note added here meanwhile keeps it.
        foreach (var note in rows.Values.Where(x => IsGone(x, SyncKinds.Note, gone)).OrderBy(x => x.ParentId is null ? 1 : 0).ToList())
        {
            if (rows.Values.Any(x => x.ParentId == note.Id && note.Id != 0 && !IsGone(x, SyncKinds.Note, gone)))
            {
                status[(SyncKinds.Note, KeyOf(note.SyncId))] = SyncApplyStatus.Stale;
                continue;
            }

            db.Notes.Remove(note);
        }
    }

    private async Task WriteTodosAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone, CancellationToken cancellationToken)
    {
        if (accepted.All(x => x.Kind != SyncKinds.Todo) && gone.All(x => x.Kind != SyncKinds.Todo))
        {
            return;
        }

        // Deleted ones too: an item somebody took back with "Undo" comes to life here as well.
        var rows = await db.ChecklistItems.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.SyncId, cancellationToken);
        foreach (var (id, item) in Of(accepted, SyncKinds.Todo))
        {
            var content = item.Todo!;
            var todo = RowFor(db.ChecklistItems, rows, id, item, userId);
            todo.Title = Clip(content.Title, 180)!;
            todo.Description = Clip(content.Description, 1000);
            todo.Status = content.Status;
            todo.Priority = content.Priority;
            todo.DueDate = content.DueDate;
            todo.CompletedAt = content.CompletedAt;
            todo.CreatedAt = content.CreatedAt;
            todo.DeletedAt = null;
        }

        var now = DateTime.UtcNow;
        foreach (var todo in rows.Values.Where(x => IsGone(x, SyncKinds.Todo, gone)))
        {
            todo.DeletedAt = now;
        }
    }

    private async Task WriteFocusAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone, CancellationToken cancellationToken)
    {
        if (accepted.All(x => x.Kind != SyncKinds.Focus) && gone.All(x => x.Kind != SyncKinds.Focus))
        {
            return;
        }

        var rows = await db.FocusSessions.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.SyncId, cancellationToken);
        var todos = await db.ChecklistItems.Where(x => x.UserId == userId && x.DeletedAt == null).Select(x => new { x.Id, x.SyncId }).ToDictionaryAsync(x => x.SyncId, x => x.Id, cancellationToken);
        foreach (var (id, item) in Of(accepted, SyncKinds.Focus))
        {
            var content = item.Focus!;
            var session = RowFor(db.FocusSessions, rows, id, item, userId);
            session.DurationMinutes = content.DurationMinutes;
            session.StartedAt = content.StartedAt;
            session.CompletedAt = content.CompletedAt;
            session.Note = Clip(content.Note, 500);
            session.ChecklistItemId = Guid.TryParse(content.Todo, out var todo) && todos.TryGetValue(todo, out var todoId) ? todoId : null;
        }

        db.FocusSessions.RemoveRange(rows.Values.Where(x => IsGone(x, SyncKinds.Focus, gone)));
    }

    private async Task WriteLinksAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone, IReadOnlyList<SyncCount> counts, CancellationToken cancellationToken)
    {
        if (accepted.All(x => x.Kind != SyncKinds.Link) && gone.All(x => x.Kind != SyncKinds.Link) && counts.All(x => x.Kind != SyncKinds.Link))
        {
            return;
        }

        var rows = await db.QuickLinks.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.SyncId, cancellationToken);
        foreach (var (id, item) in Of(accepted, SyncKinds.Link))
        {
            var content = item.Link!;
            var link = RowFor(db.QuickLinks, rows, id, item, userId);
            link.Title = Clip(content.Title, 120)!;
            link.Url = Clip(content.Url, 1000)!;
            link.GroupName = Clip(content.GroupName, 80);
            link.SortOrder = content.SortOrder;
            link.IsPinned = content.IsPinned;
            link.CreatedAt = content.CreatedAt;
        }

        foreach (var (key, count, usedAt) in Counts(accepted, counts, SyncKinds.Link))
        {
            if (rows.TryGetValue(key, out var link))
            {
                link.OpenCount = Math.Max(link.OpenCount, count);
                link.LastOpenedAt = Later(link.LastOpenedAt, usedAt);
            }
        }

        db.QuickLinks.RemoveRange(rows.Values.Where(x => IsGone(x, SyncKinds.Link, gone)));
    }

    private async Task WritePromptsAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone, IReadOnlyList<SyncCount> counts, CancellationToken cancellationToken)
    {
        if (accepted.All(x => x.Kind != SyncKinds.Prompt) && gone.All(x => x.Kind != SyncKinds.Prompt) && counts.All(x => x.Kind != SyncKinds.Prompt))
        {
            return;
        }

        var rows = await db.PromptTemplates.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.SyncId, cancellationToken);
        foreach (var (id, item) in Of(accepted, SyncKinds.Prompt))
        {
            var content = item.Prompt!;
            var prompt = RowFor(db.PromptTemplates, rows, id, item, userId);
            prompt.Name = Clip(content.Name, 140)!;
            prompt.Category = content.Category;
            prompt.Description = Clip(content.Description, 500);
            prompt.InputVariables = Clip(content.InputVariables, 1000);
            prompt.OutputFormat = Clip(content.OutputFormat, 1000);
            prompt.Content = content.Content;
            prompt.IsPinned = content.IsPinned;
            prompt.CreatedAt = content.CreatedAt;
            prompt.UpdatedAt = content.UpdatedAt;
        }

        foreach (var (key, count, usedAt) in Counts(accepted, counts, SyncKinds.Prompt))
        {
            if (rows.TryGetValue(key, out var prompt))
            {
                prompt.UseCount = Math.Max(prompt.UseCount, count);
                prompt.LastUsedAt = Later(prompt.LastUsedAt, usedAt);
            }
        }

        db.PromptTemplates.RemoveRange(rows.Values.Where(x => IsGone(x, SyncKinds.Prompt, gone)));
    }

    private static IEnumerable<(Guid Key, int Count, DateTime? UsedAt)> Counts(List<SyncItem> accepted, IReadOnlyList<SyncCount> counts, string kind) =>
        Of(accepted, kind).Select(x => (x.Id, x.Item.Count, x.Item.LastUsedAt))
            .Concat(counts.Where(x => x.Kind == kind && Guid.TryParse(x.Key, out _)).Select(x => (Guid.Parse(x.Key), x.Count, x.LastUsedAt)));

    private static DateTime? Later(DateTime? a, DateTime? b) => a is null || (b is not null && b.Value.Ticks > a.Value.Ticks) ? b : a;

    private string AvatarFolder(string userId) => Path.Combine(storage.UploadsPath, "images", "profile", userId);

    private async Task<SyncItem?> ReadAvatarAsync(string userId, CancellationToken cancellationToken)
    {
        var url = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.AvatarUrl).FirstOrDefaultAsync(cancellationToken);
        if (url is null || !url.StartsWith($"/uploads/images/profile/{userId}/", StringComparison.Ordinal))
        {
            return null;
        }

        var name = Path.GetFileName(url);
        var path = Path.Combine(AvatarFolder(userId), name);
        if (!AvatarExtensions.Contains(Path.GetExtension(name)) || !File.Exists(path))
        {
            return null;
        }

        // "avatar-20261225031500123-….png": when it was put here (UserProfileService, WriteAvatarAsync).
        var parts = name.Split('-');
        var changed = parts.Length > 1 && DateTime.TryParseExact(parts[1], "yyyyMMddHHmmssfff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at
            : File.GetLastWriteTimeUtc(path);
        return new SyncItem
        {
            Kind = SyncKinds.Avatar,
            Key = SyncItem.Me,
            ChangedAtUtc = changed,
            Avatar = new AvatarContent(Path.GetExtension(name).ToLowerInvariant(), Convert.ToBase64String(await File.ReadAllBytesAsync(path, cancellationToken)))
        };
    }

    private async Task WriteAvatarAsync(string userId, List<SyncItem> accepted, HashSet<(string Kind, string Key)> gone, CancellationToken cancellationToken)
    {
        var item = accepted.FirstOrDefault(x => x.Kind == SyncKinds.Avatar);
        if (item is null && !gone.Contains((SyncKinds.Avatar, SyncItem.Me)))
        {
            return;
        }

        var user = await db.Users.FirstAsync(x => x.Id == userId, cancellationToken);
        if (item is null)
        {
            user.AvatarUrl = null;
            return;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(item.Avatar!.Base64);
        }
        catch (FormatException ex)
        {
            logger.LogWarning(ex, "A profile photo from another copy could not be read.");
            return;
        }

        Directory.CreateDirectory(AvatarFolder(userId));
        var name = $"avatar-{item.ChangedAtUtc.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}{item.Avatar.Extension.ToLowerInvariant()}";
        await File.WriteAllBytesAsync(Path.Combine(AvatarFolder(userId), name), bytes, cancellationToken);
        user.AvatarUrl = $"/uploads/images/profile/{userId}/{name}";
    }

    private async Task WriteJiraAsync(string userId, List<SyncItem> accepted, CancellationToken cancellationToken)
    {
        foreach (var item in accepted.Where(x => x.Kind == SyncKinds.JiraSettings))
        {
            var row = await db.JiraCatalogs.FirstOrDefaultAsync(x => x.UserId == userId && x.BaseUrl == item.Key && x.Kind == JiraCatalogKinds.Settings, cancellationToken);
            if (row is null)
            {
                row = new JiraCatalog { UserId = userId, BaseUrl = item.Key, Kind = JiraCatalogKinds.Settings };
                db.JiraCatalogs.Add(row);
            }

            row.Data = JsonSerializer.Serialize(item.Jira, Stored);
            row.ItemCount = item.Jira!.WaitingStatuses?.Count ?? 0;
            row.SyncedAt = item.ChangedAtUtc;
        }
    }

    private async Task WriteAiAsync(string userId, List<SyncItem> accepted, CancellationToken cancellationToken)
    {
        if (accepted.FirstOrDefault(x => x.Kind == SyncKinds.AiRules) is not { Ai: { } ai } item)
        {
            return;
        }

        var row = await db.AiSettings.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (row is null)
        {
            row = new AiSettings { UserId = userId };
            db.AiSettings.Add(row);
        }

        // Everything else in there belongs to this computer: the switch, the source folder, the connections, MCP.
        JsonObject data;
        try
        {
            data = JsonNode.Parse(row.Data) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            data = [];
        }

        data["blockedProjects"] = JsonSerializer.SerializeToNode(ai.BlockedProjects, Stored);
        data["dailyLimit"] = Math.Clamp(ai.DailyLimit, 1, AiRules.MaxDailyLimit);
        data["maxParallel"] = Math.Clamp(ai.MaxParallel, 1, AiRules.MaxParallelLimit);
        data["assistantAuto"] = ai.AssistantAuto;
        row.Data = data.ToJsonString(Stored);
        row.UpdatedAt = item.ChangedAtUtc;
    }

    private async Task WriteActivityAsync(string userId, List<SyncItem> accepted, CancellationToken cancellationToken)
    {
        var items = Of(accepted, SyncKinds.Activity).ToList();
        if (items.Count == 0)
        {
            return;
        }

        // Any age: a line that was read as missing may only have left the window that is carried.
        var known = (await db.ActivityLogs.Where(x => x.UserId == userId).Select(x => x.SyncId).ToListAsync(cancellationToken)).ToHashSet();
        db.ActivityLogs.AddRange(items.Where(x => known.Add(x.Id)).Select(x => new ActivityLog
        {
            UserId = userId,
            SyncId = x.Id,
            ActionType = x.Item.Activity!.Action,
            EntityType = x.Item.Activity.Entity,
            EntityId = Clip(x.Item.Activity.EntityId, 80),
            Summary = Clip(x.Item.Activity.Summary, 300)!,
            CreatedAt = x.Item.Activity.CreatedAt
        }));
    }

    private static T? Parse<T>(string data) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(data, Stored);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
