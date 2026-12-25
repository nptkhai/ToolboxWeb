using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Backup;

namespace ToolboxWeb.Tests;

/// <summary>Backups of one account and of the whole site, and the data file between copies.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly SyncCopy _copy = new("Server");

    public void Dispose() => _copy.Dispose();

    private Note ServerNote() => new()
    {
        UserId = "an",
        Title = "Server",
        Content = "x",
        Format = NoteFormat.Server,
        Server = new NoteServerConnection { Host = "db.test", ProtectedPassword = _copy.Secrets.Protect("an", "p@ss") }
    };

    [Fact]
    public async Task Replace_puts_everything_back_and_keeps_what_was_there()
    {
        await _copy.AddAsync(ServerNote(), new Note { UserId = "an", Title = "Gone later", Content = "y" }, new Note { UserId = "binh", Title = "Other", Content = "z" });
        var backup = await _copy.Backups.CreateAsync("an", BackupReasons.Manual);
        Assert.Equal(2, backup.Counts[SyncKinds.Note]);
        await _copy.EditAsync(async db =>
        {
            db.Notes.Remove(await db.Notes.SingleAsync(x => x.Title == "Gone later"));
            db.Notes.Add(new Note { UserId = "an", Title = "Newer", Content = "n" });
            var note = await db.Notes.SingleAsync(x => x.Title == "Server");
            note.Content = "changed";
            note.Server.ProtectedPassword = _copy.Secrets.Protect("an", "other");
            return 0;
        });

        var items = (await _copy.Backups.OpenAsync("an", backup.Id))!.Items;
        var preview = await _copy.Restore.PreviewAsync("an", items, RestoreMode.Replace);
        Assert.Equal((1, 1, 1), (preview.New, preview.Changed, preview.Deleted));
        var done = await _copy.Backups.RestoreAsync("an", items, RestoreMode.Replace);
        Assert.Equal((1, 1, 1), (done.New, done.Changed, done.Deleted));
        var notes = await _copy.NotesAsync();
        Assert.Equal(["Gone later", "Server"], notes.Select(x => x.Title));
        Assert.Equal(("x", "p@ss"), (notes[1].Content, _copy.Secrets.Unprotect("an", notes[1].Server.ProtectedPassword!)));
        Assert.Single(await _copy.NotesAsync("binh"));

        // What was there before the restore is a backup of its own.
        var before = (await _copy.Backups.ListAsync("an")).Single(x => x.Reason == BackupReasons.Restore);
        Assert.Contains((await _copy.Backups.OpenAsync("an", before.Id))!.Items, x => x.Note?.Title == "Newer");
    }

    [Fact]
    public async Task Adding_what_is_missing_changes_nothing_else()
    {
        await _copy.AddAsync(ServerNote(), new Note { UserId = "an", Title = "Gone later", Content = "y" });
        var backup = await _copy.Backups.CreateAsync("an", BackupReasons.Manual);
        await _copy.EditAsync(async db =>
        {
            db.Notes.Remove(await db.Notes.SingleAsync(x => x.Title == "Gone later"));
            (await db.Notes.SingleAsync(x => x.Title == "Server")).Content = "changed";
            return 0;
        });
        var done = await _copy.Backups.RestoreAsync("an", (await _copy.Backups.OpenAsync("an", backup.Id))!.Items, RestoreMode.AddMissing);
        Assert.Equal((1, 0, 0), (done.New, done.Changed, done.Deleted));
        Assert.Equal(["y", "changed"], (await _copy.NotesAsync()).Select(x => x.Content));
    }

    [Fact]
    public async Task A_downloaded_backup_has_no_password_and_restoring_it_keeps_the_one_here()
    {
        await _copy.AddAsync(ServerNote());
        var backup = await _copy.Backups.CreateAsync("an", BackupReasons.Manual);
        var bytes = (await _copy.Backups.DownloadAsync("an", backup.Id))!;
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("p@ss", text);
        Assert.DoesNotContain("rotectedPassword", text);
        Assert.DoesNotContain("rotectedPassword", Encoding.UTF8.GetString(await _copy.Transfer.ExportAsync("an")));

        var (file, error) = _copy.Transfer.Read(new MemoryStream(bytes));
        Assert.Null(error);
        Assert.False((await _copy.Restore.PreviewAsync("an", file!.Items, RestoreMode.Replace)).HasWork);
        Assert.Equal(0, (await _copy.Transfer.PreviewAsync("an", file)).TotalNew);
    }

    [Fact]
    public async Task Backups_belong_to_one_account_and_old_ones_go()
    {
        var first = await _copy.Backups.CreateAsync("an", BackupReasons.Manual);
        Assert.Null(await _copy.Backups.OpenAsync("binh", first.Id));
        Assert.False(_copy.Backups.Delete("binh", first.Id));
        foreach (var id in new[] { "..\\an\\" + first.Id, "../../app", first.Id + "\n", "", null })
        {
            Assert.Null(await _copy.Backups.OpenAsync("an", id));
        }

        for (var i = 0; i < UserBackupService.Kept + 2; i++)
        {
            await _copy.Backups.CreateAsync("an", BackupReasons.Manual);
        }

        await _copy.Backups.EnsureBeforeSyncAsync("an");
        await _copy.Backups.EnsureBeforeSyncAsync("an");
        var list = await _copy.Backups.ListAsync("an");
        Assert.Equal((UserBackupService.Kept, 1), (list.Count(x => x.Reason == BackupReasons.Manual), list.Count(x => x.Reason == BackupReasons.Daily)));
        Assert.DoesNotContain(list, x => x.Id == first.Id);
        _copy.Backups.DeleteAll("an");
        Assert.Empty(await _copy.Backups.ListAsync("an"));
    }

    [Fact]
    public async Task A_file_of_an_older_Toolkit_is_still_read()
    {
        const string v1 = """
            { "format": "toolkit.export", "version": 1, "exportedAtUtc": "2026-11-20T01:00:00Z", "appVersion": "1.2.0",
              "notes": [
                { "id": 8, "parentId": 5, "title": "Sub", "content": "b", "isPinned": false, "format": "Text", "createdAt": "2026-11-01T01:00:01" },
                { "id": 5, "title": "Group", "content": "a", "isPinned": true, "format": "Mixed", "createdAt": "2026-11-01T01:00:00", "host": null } ],
              "checklist": [ { "id": 3, "title": "Do", "status": "Todo", "priority": "High", "createdAt": "2026-11-02T01:00:00" } ],
              "focusSessions": [ { "durationMinutes": 25, "startedAt": "2026-11-02T02:00:00", "completedAt": "2026-11-02T02:25:00", "checklistItemId": 3 } ],
              "quickLinks": [ { "title": "L", "url": "https://a.test", "sortOrder": 0, "isPinned": false, "openCount": 4, "createdAt": "2026-11-02T01:00:00" } ],
              "prompts": [ { "name": "P", "category": "General", "content": "c", "isPinned": false, "useCount": 2, "createdAt": "2026-11-02T01:00:00" } ] }
            """;
        var (file, error) = _copy.Transfer.Read(new MemoryStream(Encoding.UTF8.GetBytes(v1)));
        Assert.Null(error);
        Assert.Equal(6, (await _copy.Transfer.ImportAsync("an", file!)).TotalNew);
        var notes = await _copy.NotesAsync();
        Assert.Equal(notes.Single(x => x.Title == "Group").Id, notes.Single(x => x.Title == "Sub").ParentId);
        Assert.Equal("Do", (await _copy.Db.FocusSessions.AsNoTracking().Include(x => x.ChecklistItem).SingleAsync()).ChecklistItem!.Title);
        Assert.Equal(4, (await _copy.Db.QuickLinks.AsNoTracking().SingleAsync()).OpenCount);

        // The same file again, read anew: it has no keys, but the items are recognised.
        var again = _copy.Transfer.Read(new MemoryStream(Encoding.UTF8.GetBytes(v1))).File!;
        Assert.Equal((0, 6), (await _copy.Transfer.PreviewAsync("an", again) is var preview ? (preview.TotalNew, preview.Counts.Sum(x => x.Existing)) : default));
    }

    [Theory]
    [InlineData("not json", "DataTransfer.Error.NotToolkit")]
    [InlineData("""{"format":"other","version":1}""", "DataTransfer.Error.NotToolkit")]
    [InlineData("""{"format":"toolkit.export","version":3}""", "DataTransfer.Error.Version")]
    [InlineData("""{"format":"toolkit.export","version":2,"items":[{"kind":"todo","todo":{"status":"What"}}]}""", "DataTransfer.Error.NotToolkit")]
    public void Other_files_are_refused(string text, string error) =>
        Assert.Equal((null, error), _copy.Transfer.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));

    [Fact]
    public async Task An_edited_file_cannot_bring_strange_items()
    {
        var file = DataTransferFile.Read(new MemoryStream(Encoding.UTF8.GetBytes("""
            {"format":"toolkit.export","version":2,"items":[
              {"kind":"link","key":"8e2b8a52-6a57-4a4f-9d1c-0c3b7b7f0001","link":{"title":"x","url":"javascript:alert(1)"}},
              {"kind":"note","key":"..","note":{"title":"x","content":"y","format":"Text"}},
              {"kind":"what","key":"a"},
              {"kind":"todo","key":"8e2b8a52-6a57-4a4f-9d1c-0c3b7b7f0002","todo":{"title":"Fine","status":"Todo","priority":"Normal"}}]}
            """))).File!;
        Assert.Equal(1, (await _copy.Transfer.ImportAsync("an", file)).TotalNew);
        Assert.Equal("Fine", (await _copy.Db.ChecklistItems.AsNoTracking().SingleAsync()).Title);
    }

    [Fact]
    public async Task The_backup_of_the_site_opens_again_with_its_keys()
    {
        // A database on disk this time, as the site has it.
        Directory.CreateDirectory(_copy.Storage.DataProtectionKeysPath);
        await File.WriteAllTextAsync(Path.Combine(_copy.Storage.DataProtectionKeysPath, "key-1.xml"), "<key />");
        Directory.CreateDirectory(Path.Combine(_copy.Storage.UploadsPath, "images"));
        await File.WriteAllTextAsync(Path.Combine(_copy.Storage.UploadsPath, "images", "a.png"), "png");
        await using (var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_copy.Storage.DatabasePath};Pooling=False").Options))
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlAsync($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
            db.Notes.Add(ServerNote());
            await db.SaveChangesAsync();

            var service = new SystemBackupService(_copy.Storage, Options.Create(new BackupOptions { Keep = 2 }), NullLogger<SystemBackupService>.Instance);
            var now = DateTime.UtcNow;
            var file = await service.RunIfDueAsync(now);
            Assert.NotNull(file);
            Assert.Null(await service.RunIfDueAsync(now.AddHours(23)));
            Assert.NotNull(await service.RunIfDueAsync(now.AddHours(25)));
            Assert.NotNull(await service.RunIfDueAsync(now.AddHours(50)));
            Assert.Equal(2, Directory.GetFiles(service.Folder, "*.zip").Length);
            Assert.False(File.Exists(file));
            Assert.All(Directory.GetFiles(service.Folder), x => Assert.True(x.EndsWith(".zip", StringComparison.Ordinal) || Path.GetFileName(x) == ".lock", x));

            var target = Path.Combine(_copy.Folder, "again");
            ZipFile.ExtractToDirectory(Directory.GetFiles(service.Folder, "*.zip").First(), target);
            Assert.True(File.Exists(Path.Combine(target, "keys", "key-1.xml")));
            Assert.Equal("png", await File.ReadAllTextAsync(Path.Combine(target, "uploads", "images", "a.png")));
            await using var again = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={Path.Combine(target, "app.db")};Pooling=False").Options);
            Assert.Equal("p@ss", _copy.Secrets.Unprotect("an", (await again.Notes.SingleAsync()).Server.ProtectedPassword!));
        }

        SqliteConnection.ClearAllPools();
    }
}
