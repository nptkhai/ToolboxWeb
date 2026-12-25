using System.Text.Json;
using System.Text.Json.Serialization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// "Toolkit data" file (format <c>toolkit.export</c>): everything a person keeps in Toolkit, to move
/// it between copies or to keep as a backup (docs/BACKUP_SYNC.md). Version 2 holds the items as they
/// are synced, each with the key that names it in every copy; version 1 is still read. Not included:
/// the developer demo rows and saved passwords and keys (a backup that stays on this copy keeps the
/// encrypted password of a note, see UserBackupService).
/// </summary>
public sealed class DataTransferFile
{
    public const string FormatName = "toolkit.export";
    public const int CurrentVersion = 2;

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = CurrentVersion;
    public DateTime ExportedAtUtc { get; set; }
    public string? AppVersion { get; set; }
    public List<SyncItem> Items { get; set; } = [];

    public static DataTransferFile Of(IEnumerable<SyncItem> items) => new()
    {
        ExportedAtUtc = DateTime.UtcNow,
        AppVersion = Infrastructure.Hosting.AppVersion.Version,
        Items = items.ToList()
    };

    /// <summary>Reads a file of any version; null with an error key when it is not a Toolkit data file.</summary>
    public static (DataTransferFile? File, string? ErrorKey) Read(Stream stream)
    {
        try
        {
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != FormatName)
            {
                return (null, "DataTransfer.Error.NotToolkit");
            }

            var version = root.TryGetProperty("version", out var number) && number.TryGetInt32(out var value) ? value : 0;
            var file = version switch
            {
                1 => root.Deserialize<DataTransferFileV1>(DataTransferFileV1.Json)?.ToCurrent(),
                CurrentVersion => root.Deserialize<DataTransferFile>(SyncProtocol.Json),
                _ => null
            };
            return file?.Items is null
                ? (null, version is 1 or CurrentVersion ? "DataTransfer.Error.NotToolkit" : "DataTransfer.Error.Version")
                : (file, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return (null, "DataTransfer.Error.NotToolkit");
        }
    }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions(SyncProtocol.Json) { WriteIndented = true });
}

/// <summary>The file Toolkit 1.0 to 1.2 wrote: numbers of the old database instead of keys. Only read.</summary>
internal sealed class DataTransferFileV1
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public DateTime ExportedAtUtc { get; set; }
    public string? AppVersion { get; set; }
    public List<ExportNote> Notes { get; set; } = [];
    public List<ExportChecklistItem> Checklist { get; set; } = [];
    public List<ExportFocusSession> FocusSessions { get; set; } = [];
    public List<ExportQuickLink> QuickLinks { get; set; } = [];
    public List<ExportPrompt> Prompts { get; set; } = [];
    public ExportAvatar? Avatar { get; set; }

    internal sealed record ExportNote(int Id, int? ParentId, string Title, string Content, string? Tags, bool IsPinned, NoteFormat Format,
        DateTime CreatedAt, DateTime? UpdatedAt, string? Host, int? Port, string? Username, string? Database);

    internal sealed record ExportChecklistItem(int Id, string Title, string? Description, ChecklistStatus Status, ChecklistPriority Priority,
        DateTime? DueDate, DateTime CreatedAt, DateTime? CompletedAt);

    internal sealed record ExportFocusSession(int DurationMinutes, DateTime StartedAt, DateTime CompletedAt, string? Note, int? ChecklistItemId);

    internal sealed record ExportQuickLink(string Title, string Url, string? GroupName, int SortOrder, bool IsPinned, int OpenCount,
        DateTime CreatedAt, DateTime? LastOpenedAt);

    internal sealed record ExportPrompt(string Name, PromptCategory Category, string? Description, string? InputVariables, string? OutputFormat,
        string Content, bool IsPinned, int UseCount, DateTime CreatedAt, DateTime? UpdatedAt, DateTime? LastUsedAt);

    internal sealed record ExportAvatar(string Extension, string Base64);

    public DataTransferFile ToCurrent()
    {
        static string NewKey() => Guid.NewGuid().ToString("d");
        var notes = Notes.DistinctBy(x => x.Id).ToDictionary(x => x.Id, _ => NewKey());
        var todos = Checklist.DistinctBy(x => x.Id).ToDictionary(x => x.Id, _ => NewKey());
        var items = new List<SyncItem>();
        items.AddRange(Notes.OrderBy(x => x.ParentId is null ? 0 : 1).Select(x => new SyncItem
        {
            Kind = SyncKinds.Note,
            Key = notes[x.Id],
            ChangedAtUtc = x.UpdatedAt ?? x.CreatedAt,
            Note = new NoteContent(x.ParentId is { } parent ? notes.GetValueOrDefault(parent) : null, x.Title, x.Content, x.Tags, x.IsPinned, x.Format,
                x.Host, x.Port, x.Username, x.Database, x.CreatedAt, x.UpdatedAt)
        }));
        items.AddRange(Checklist.Select(x => new SyncItem
        {
            Kind = SyncKinds.Todo,
            Key = todos[x.Id],
            ChangedAtUtc = x.CompletedAt ?? x.CreatedAt,
            Todo = new TodoContent(x.Title, x.Description, x.Status, x.Priority, x.DueDate, x.CompletedAt, x.CreatedAt)
        }));
        items.AddRange(FocusSessions.Select(x => new SyncItem
        {
            Kind = SyncKinds.Focus,
            Key = NewKey(),
            ChangedAtUtc = x.CompletedAt,
            Focus = new FocusContent(x.DurationMinutes, x.StartedAt, x.CompletedAt, x.Note, x.ChecklistItemId is { } todo ? todos.GetValueOrDefault(todo) : null)
        }));
        items.AddRange(QuickLinks.Select(x => new SyncItem
        {
            Kind = SyncKinds.Link,
            Key = NewKey(),
            ChangedAtUtc = x.CreatedAt,
            Count = x.OpenCount,
            LastUsedAt = x.LastOpenedAt,
            Link = new LinkContent(x.Title, x.Url, x.GroupName, x.SortOrder, x.IsPinned, x.CreatedAt)
        }));
        items.AddRange(Prompts.Select(x => new SyncItem
        {
            Kind = SyncKinds.Prompt,
            Key = NewKey(),
            ChangedAtUtc = x.UpdatedAt ?? x.CreatedAt,
            Count = x.UseCount,
            LastUsedAt = x.LastUsedAt,
            Prompt = new PromptContent(x.Name, x.Category, x.Description, x.InputVariables, x.OutputFormat, x.Content, x.IsPinned, x.CreatedAt, x.UpdatedAt)
        }));
        if (Avatar is not null)
        {
            items.Add(new SyncItem { Kind = SyncKinds.Avatar, Key = SyncItem.Me, ChangedAtUtc = ExportedAtUtc, Avatar = new AvatarContent(Avatar.Extension, Avatar.Base64) });
        }

        return new DataTransferFile { Version = 1, ExportedAtUtc = ExportedAtUtc, AppVersion = AppVersion, Items = items };
    }
}

/// <summary>How many items of each kind a file brings, and how many of them are already here.</summary>
public sealed record DataTransferCount(string Kind, int New, int Existing);

public sealed record DataTransferPreview(IReadOnlyList<DataTransferCount> Counts, bool HasAvatar, DateTime ExportedAtUtc, string? AppVersion)
{
    public int TotalNew => Counts.Sum(x => x.New);

    public int NewOf(string kind) => Counts.FirstOrDefault(x => x.Kind == kind)?.New ?? 0;
}

public interface IDataTransferService
{
    /// <summary>The account's data as a file. Saved passwords stay out of it.</summary>
    Task<byte[]> ExportAsync(string userId);

    /// <summary>Reads a file; null with an error key when it is not a Toolkit data file.</summary>
    (DataTransferFile? File, string? ErrorKey) Read(Stream stream);

    /// <summary>What an import would add. Items already here (the same key; or the same title and time, address, prompt name) are skipped.</summary>
    Task<DataTransferPreview> PreviewAsync(string userId, DataTransferFile file);

    /// <summary>Adds the new items to the user's data in one transaction; returns what was added.</summary>
    Task<DataTransferPreview> ImportAsync(string userId, DataTransferFile file);
}

public sealed class DataTransferService(ISyncRecordStore records, IDataRestoreService restore) : IDataTransferService
{
    public const long MaxFileBytes = 50 * 1024 * 1024;

    public async Task<byte[]> ExportAsync(string userId) =>
        DataTransferFile.Of((await records.ReadAsync(userId)).Select(WithoutPassword)).ToBytes();

    /// <summary>For a file that leaves this copy: neither the password nor its encrypted form.</summary>
    public static SyncItem WithoutPassword(SyncItem item) => item with { Password = null, PasswordKnown = false, ProtectedPassword = null };

    public (DataTransferFile? File, string? ErrorKey) Read(Stream stream) => DataTransferFile.Read(stream);

    public async Task<DataTransferPreview> PreviewAsync(string userId, DataTransferFile file) =>
        View(file, await restore.PreviewAsync(userId, FromFile(file), RestoreMode.AddMissing));

    public async Task<DataTransferPreview> ImportAsync(string userId, DataTransferFile file) =>
        View(file, await restore.RestoreAsync(userId, FromFile(file), RestoreMode.AddMissing));

    // Whatever an edited file claims to know about a password is not taken.
    private static List<SyncItem> FromFile(DataTransferFile file) => file.Items.Select(WithoutPassword).ToList();

    private static DataTransferPreview View(DataTransferFile file, RestorePreview preview) => new(
        preview.Counts.Where(x => x.Kind != SyncKinds.Avatar).Select(x => new DataTransferCount(x.Kind, x.New, x.Same)).ToList(),
        preview.Of(SyncKinds.Avatar).New > 0,
        file.ExportedAtUtc,
        file.AppVersion);
}
