using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>
/// One item as it travels between two copies of Toolkit and as a backup stores it. Exactly one of the
/// content properties is set, the one <see cref="Kind"/> names. Changing what they hold changes the
/// hashes on both sides: raise <see cref="SyncProtocol.Version"/> then.
/// </summary>
public sealed record SyncItem
{
    /// <summary>One of <see cref="SyncKinds"/>.</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>The SyncId ("d" format), or what names a single setting: a Jira address, <see cref="Me"/>.</summary>
    public string Key { get; init; } = string.Empty;

    public DateTime ChangedAtUtc { get; init; }

    /// <summary>How often a link or prompt was used, and when last. Not part of the content: the higher number wins.</summary>
    public int Count { get; init; }
    public DateTime? LastUsedAt { get; init; }

    /// <summary>The password of a server note in plain text. Only between two copies over a safe connection, never in a file.</summary>
    public string? Password { get; init; }

    /// <summary>False when this side cannot tell the password (a file, another key ring): the receiver keeps the one it has.</summary>
    public bool PasswordKnown { get; init; }

    /// <summary>The password as the database of this copy stores it; only in backups that stay on this copy.</summary>
    public string? ProtectedPassword { get; init; }

    public NoteContent? Note { get; init; }
    public TodoContent? Todo { get; init; }
    public FocusContent? Focus { get; init; }
    public LinkContent? Link { get; init; }
    public PromptContent? Prompt { get; init; }
    public AvatarContent? Avatar { get; init; }
    public JiraCatalogSettings? Jira { get; init; }
    public AiRulesContent? Ai { get; init; }
    public ActivityContent? Activity { get; init; }

    /// <summary>The key of the kinds an account has once.</summary>
    public const string Me = "me";

    [JsonIgnore]
    public (string Kind, string Key) Id => (Kind, Key);

    /// <summary>The group a sub-note belongs to.</summary>
    [JsonIgnore]
    public string? ParentKey => Note?.Parent;

    /// <summary>What a list calls it.</summary>
    [JsonIgnore]
    public string Title => Kind switch
    {
        SyncKinds.Note => Note?.Title,
        SyncKinds.Todo => Todo?.Title,
        SyncKinds.Focus => Focus is { } focus ? focus.Note ?? focus.StartedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null,
        SyncKinds.Link => Link?.Title,
        SyncKinds.Prompt => Prompt?.Name,
        SyncKinds.Activity => Activity?.Summary,
        _ => Key
    } ?? Key;

    /// <summary>
    /// Recognises the same item in two copies that were never synced, as the file import always did:
    /// a title made at the same second, an address, a prompt's name. Null when nothing tells.
    /// </summary>
    [JsonIgnore]
    public string? Match => Kind switch
    {
        SyncKinds.Note => Note is { } note ? note.Title + "|" + Stamp(note.CreatedAt) : null,
        SyncKinds.Todo => Todo is { } todo ? todo.Title + "|" + Stamp(todo.CreatedAt) : null,
        SyncKinds.Focus => Focus is { } focus ? Stamp(focus.StartedAt) : null,
        SyncKinds.Link => Link is { } link ? QuickLinkUrl.Key(link.Url) : null,
        SyncKinds.Prompt => Prompt?.Name.ToLowerInvariant(),
        _ => null
    };

    private static string Stamp(DateTime time) => time.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record NoteContent(string? Parent, string Title, string Content, string? Tags, bool IsPinned, NoteFormat Format,
    string? Host, int? Port, string? Username, string? Database, DateTime CreatedAt, DateTime? UpdatedAt);

public sealed record TodoContent(string Title, string? Description, ChecklistStatus Status, ChecklistPriority Priority,
    DateTime? DueDate, DateTime? CompletedAt, DateTime CreatedAt);

public sealed record FocusContent(int DurationMinutes, DateTime StartedAt, DateTime CompletedAt, string? Note, string? Todo);

public sealed record LinkContent(string Title, string Url, string? GroupName, int SortOrder, bool IsPinned, DateTime CreatedAt);

public sealed record PromptContent(string Name, PromptCategory Category, string? Description, string? InputVariables, string? OutputFormat,
    string Content, bool IsPinned, DateTime CreatedAt, DateTime? UpdatedAt);

public sealed record AvatarContent(string Extension, string Base64);

public sealed record AiRulesContent(List<string> BlockedProjects, int DailyLimit, int MaxParallel, bool AssistantAuto);

public sealed record ActivityContent(ActivityActionType Action, ActivityEntityType Entity, string? EntityId, string Summary, DateTime CreatedAt);

/// <summary>An item without its content: enough to see what changed.</summary>
public sealed record SyncMark(string Kind, string Key, string Hash, DateTime ChangedAtUtc, string? Match, string? ParentKey, string? Title, int Count, DateTime? LastUsedAt)
{
    [JsonIgnore]
    public (string Kind, string Key) Id => (Kind, Key);
}

/// <param name="Expected">The hash the sender saw on this side; null when the item was not there. Anything else now: left alone.</param>
public sealed record SyncUpsert(SyncItem Item, string? Expected);

public sealed record SyncDelete(string Kind, string Key, string? Expected);

public sealed record SyncCount(string Kind, string Key, int Count, DateTime? LastUsedAt);

public enum SyncApplyStatus
{
    Applied,

    /// <summary>It changed here in the meantime; the next sync looks at it again.</summary>
    Stale,

    /// <summary>This side does not take it (an address that is not one, a value it does not know).</summary>
    Rejected
}

/// <param name="Hash">The item on this side afterwards; null when it is gone.</param>
public sealed record SyncApplied(string Kind, string Key, SyncApplyStatus Status, string? Hash);

public static class SyncProtocol
{
    /// <summary>Both sides must have the same number. The app version does not tell: two builds of one version can differ.</summary>
    public const int Version = 1;

    /// <summary>How the content is written, on the wire and in backups.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new UtcDateTimeConverter() }
    };

    // SQLite gives times back without saying they are UTC; both sides must write the same text.
    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = reader.GetDateTime();
            return value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}

/// <summary>
/// Hashes the content of items. Keyed, because a password is part of it: without the key nobody
/// can try out passwords against a stored hash.
/// </summary>
public sealed class SyncHasher(byte[] key)
{
    /// <summary>For comparing inside one copy, where no hash is kept or sent.</summary>
    public static readonly SyncHasher Local = new(RandomNumberGenerator.GetBytes(32));

    /// <summary>The key both ends of a link can work out: the site only knows the hash of the token.</summary>
    public static SyncHasher ForToken(string tokenHash) => new(SHA256.HashData(Encoding.UTF8.GetBytes("toolkit-sync-hash:" + tokenHash)));

    public string Hash(SyncItem item)
    {
        // When it was made or last saved is not content: the built-in prompts of two copies are the same prompts.
        object content = item.Kind switch
        {
            SyncKinds.Note => item.Note! with { CreatedAt = default, UpdatedAt = null },
            SyncKinds.Todo => item.Todo! with { CreatedAt = default },
            SyncKinds.Focus => item.Focus!,
            SyncKinds.Link => item.Link! with { CreatedAt = default },
            SyncKinds.Prompt => item.Prompt! with { CreatedAt = default, UpdatedAt = null },
            SyncKinds.Avatar => item.Avatar!,
            SyncKinds.JiraSettings => item.Jira!,
            SyncKinds.AiRules => item.Ai!,
            SyncKinds.Activity => item.Activity!,
            _ => throw new InvalidOperationException($"Unknown kind '{item.Kind}'.")
        };
        using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(content, content.GetType(), SyncProtocol.Json));
        if (item.Password is not null)
        {
            hash.AppendData([0]);
            hash.AppendData(Encoding.UTF8.GetBytes(item.Password));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public SyncMark Mark(SyncItem item) =>
        new(item.Kind, item.Key, Hash(item), item.ChangedAtUtc, item.Match, item.ParentKey,
            item.Kind == SyncKinds.Activity ? null : item.Title is { Length: > 120 } title ? title[..120] : item.Title, item.Count, item.LastUsedAt);
}

public static class SyncItems
{
    /// <summary>Gives items other keys, in the references between them too.</summary>
    /// <param name="keys">Old key → new key, per kind.</param>
    public static List<SyncItem> WithKeys(IEnumerable<SyncItem> items, IReadOnlyDictionary<(string Kind, string Key), string> keys)
    {
        string? Of(string kind, string? key) => key is not null && keys.TryGetValue((kind, key), out var other) ? other : key;
        return items.Select(item => item with
        {
            Key = Of(item.Kind, item.Key)!,
            Note = item.Note is { Parent: not null } note ? note with { Parent = Of(SyncKinds.Note, note.Parent) } : item.Note,
            Focus = item.Focus is { Todo: not null } focus ? focus with { Todo = Of(SyncKinds.Todo, focus.Todo) } : item.Focus
        }).ToList();
    }

    /// <summary>Pairs items of two copies that were never synced (<see cref="SyncItem.Match"/>): key in the first → key in the second.</summary>
    public static Dictionary<(string Kind, string Key), string> Pair(
        IEnumerable<(string Kind, string Key, string? Match)> first,
        IEnumerable<(string Kind, string Key, string? Match)> second)
    {
        var waiting = second.Where(x => x.Match is not null)
            .GroupBy(x => (x.Kind, x.Match))
            .ToDictionary(x => x.Key, x => new Queue<string>(x.Select(i => i.Key)));
        var pairs = new Dictionary<(string Kind, string Key), string>();
        foreach (var item in first)
        {
            if (item.Match is not null && waiting.TryGetValue((item.Kind, item.Match), out var keys) && keys.TryDequeue(out var key))
            {
                pairs[(item.Kind, item.Key)] = key;
            }
        }

        return pairs;
    }

    /// <summary>
    /// Whether two versions say the same to the person: a different place in the list or a pin is
    /// no reason to keep the losing one.
    /// </summary>
    public static bool SameText(SyncItem a, SyncItem b) => SyncHasher.Local.Hash(Plain(a)) == SyncHasher.Local.Hash(Plain(b));

    private static SyncItem Plain(SyncItem item) => item with
    {
        Note = item.Note is { } note ? note with { IsPinned = false } : null,
        Link = item.Link is { } link ? link with { IsPinned = false, SortOrder = 0 } : null,
        Prompt = item.Prompt is { } prompt ? prompt with { IsPinned = false } : null
    };
}
