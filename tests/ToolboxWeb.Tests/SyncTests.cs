using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;
using ToolboxWeb.Web.ViewModels;

namespace ToolboxWeb.Tests;

/// <summary>A desktop and a site, each with its own database and encryption keys, kept in step.</summary>
public sealed class SyncTests : IDisposable
{
    private readonly SyncCopy _site = new("Server");
    private readonly SyncCopy _desk = new("Desktop");
    private readonly SyncLine _line = new();
    private readonly SyncClientService _sync;

    public SyncTests() => _sync = _desk.Client(_site, _line);

    public void Dispose()
    {
        _site.Dispose();
        _desk.Dispose();
    }

    private static Note NoteOf(string title, string content = "text", Note? parent = null) => new() { UserId = "an", Title = title, Content = content, Parent = parent };

    private async Task LinkAsync() => Assert.Null(await _sync.LinkAsync(await _site.Devices.AddAsync("an", "", "http://localhost:1023")));

    private async Task<DeviceSyncResultOf> RunAsync(SyncDirection direction = SyncDirection.Both, bool confirm = false)
    {
        var run = await _sync.RunAsync("an", direction, confirm ? 1000 : null);
        Assert.Null(run.Error);
        Assert.True(run.Done, "It asked first.");
        var result = run.Result!;
        return new(result.Received, result.Sent, result.DeletedHere, result.DeletedThere, result.Conflicts, result.Skipped);
    }

    private sealed record DeviceSyncResultOf(int Received, int Sent, int DeletedHere, int DeletedThere, int Conflicts, int Skipped);

    private static readonly DeviceSyncResultOf Nothing = new(0, 0, 0, 0, 0, 0);

    private async Task LinkedAsync()
    {
        await LinkAsync();
        await RunAsync(confirm: true);
    }

    private async Task SameAsync()
    {
        static object View(SyncItem x) => (x.Kind, x.Key, SyncHasher.Local.Hash(x), x.Count);
        Assert.Equal((await _site.Records.ReadAsync("an")).Select(View).OrderBy(x => x.ToString()), (await _desk.Records.ReadAsync("an")).Select(View).OrderBy(x => x.ToString()));
    }

    [Fact]
    public async Task The_first_sync_shows_what_it_would_do_and_changes_nothing()
    {
        await _site.AddAsync(NoteOf("From the site"));
        await LinkAsync();
        var run = await _sync.RunAsync("an", SyncDirection.Both);
        Assert.False(run.Done);
        Assert.True(run.Preview!.First);
        Assert.Equal(1, run.Preview.Kinds.Single(x => x.Kind == SyncKinds.Note).Receive);
        Assert.Equal("From the site", run.Preview.Lines.Single().Title);
        Assert.Empty(await _desk.NotesAsync());
        await RunAsync(confirm: true);
        Assert.Equal("From the site", (await _desk.NotesAsync()).Single().Title);
    }

    [Fact]
    public async Task Everything_travels_both_ways()
    {
        var group = NoteOf("Group");
        var todo = new ChecklistItem { UserId = "an", Title = "To do", DueDate = new DateTime(2026, 12, 31), Priority = ChecklistPriority.High };
        await _site.AddAsync(group, NoteOf("Sub", parent: group), todo,
            new FocusSession { UserId = "an", DurationMinutes = 25, ChecklistItem = todo },
            new QuickLink { UserId = "an", Title = "Link", Url = "https://a.test/", OpenCount = 3 },
            new JiraCatalog { UserId = "an", BaseUrl = "https://jira.test", Kind = JiraCatalogKinds.Settings, Data = """{"waitingStatuses":["Chờ"],"versionProjects":["AB"]}""" },
            new JiraCatalog { UserId = "an", BaseUrl = "https://jira.test", Kind = JiraCatalogKinds.Projects, Data = "[]" },
            new ActivityLog { UserId = "an", ActionType = ActivityActionType.Create, EntityType = ActivityEntityType.JiraIssue, EntityId = "AB-1", Summary = "Issue" },
            new ActivityLog { UserId = "an", ActionType = ActivityActionType.Create, EntityType = ActivityEntityType.Note, EntityId = "7", Summary = "Note" });
        await _desk.AddAsync(new PromptTemplate { UserId = "an", Name = "Prompt", Content = "Do {{x}}", UseCount = 2 }, NoteOf("From the desktop"));
        await LinkedAsync();
        await SameAsync();

        var sub = (await _desk.NotesAsync()).Single(x => x.Title == "Sub");
        Assert.Equal((await _desk.NotesAsync()).Single(x => x.Title == "Group").Id, sub.ParentId);
        var session = await _desk.Db.FocusSessions.AsNoTracking().Include(x => x.ChecklistItem).SingleAsync();
        Assert.Equal(("To do", new DateTime(2026, 12, 31)), (session.ChecklistItem!.Title, session.ChecklistItem.DueDate!.Value));
        // Only the person's own choices, not what Jira said.
        Assert.Equal(JiraCatalogKinds.Settings, (await _desk.Db.JiraCatalogs.AsNoTracking().SingleAsync()).Kind);
        // A row number of the other database would name something else here.
        Assert.Equal(["AB-1", null], (await _desk.Db.ActivityLogs.AsNoTracking().Where(x => x.EntityType != ActivityEntityType.DataSync).OrderBy(x => x.Summary).ToListAsync()).Select(x => x.EntityId));
        Assert.Equal("Prompt", (await _site.Db.PromptTemplates.AsNoTracking().SingleAsync()).Name);

        // Nothing left to do, and the log line about the sync is no reason for another one.
        Assert.Empty((await _sync.PreviewAsync("an", SyncDirection.Both)).Preview!.Kinds);
        Assert.Equal(Nothing, await RunAsync());

        // A line in the log travels along without being called a change.
        var revision = _sync.Link!.Revision;
        await _site.AddAsync(new ActivityLog { UserId = "an", ActionType = ActivityActionType.Use, EntityType = ActivityEntityType.QuickLink, Summary = "Opened" });
        Assert.Equal(Nothing, await RunAsync());
        Assert.Equal(revision, _sync.Link!.Revision);
        Assert.Contains(await _desk.Db.ActivityLogs.AsNoTracking().ToListAsync(), x => x.Summary == "Opened");
    }

    [Fact]
    public async Task Edits_and_deletions_follow()
    {
        await _site.AddAsync(NoteOf("A"), NoteOf("B"), NoteOf("C"), new ChecklistItem { UserId = "an", Title = "T" });
        await LinkedAsync();
        await _site.EditAsync(async db => (await db.Notes.SingleAsync(x => x.Title == "A")).Content = "edited on the site");
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync(x => x.Title == "B")).Content = "edited here");
        await _desk.EditAsync(async db => db.Notes.Remove(await db.Notes.SingleAsync(x => x.Title == "C")));
        await _site.EditAsync(async db => (await db.ChecklistItems.SingleAsync()).DeletedAt = DateTime.UtcNow);
        Assert.Equal(new(1, 1, 1, 1, 0, 0), await RunAsync());
        await SameAsync();
        Assert.Equal(["edited on the site", "edited here"], (await _desk.NotesAsync()).Select(x => x.Content));

        // Deleted by the sync, yet "Undo" brings it back, on the other side too.
        await _desk.EditAsync(async db => (await db.ChecklistItems.SingleAsync()).DeletedAt = null);
        Assert.Equal(new(0, 1, 0, 0, 0, 0), await RunAsync());
        Assert.Null((await _site.Db.ChecklistItems.AsNoTracking().SingleAsync()).DeletedAt);
    }

    [Fact]
    public async Task Pinning_counts_as_a_change_and_opening_does_not()
    {
        await _site.AddAsync(NoteOf("A"), new QuickLink { UserId = "an", Title = "L", Url = "https://a.test" });
        await LinkedAsync();
        var before = (await _desk.Db.QuickLinks.AsNoTracking().SingleAsync()).ChangedAtUtc;
        await _desk.EditAsync(async db => (await db.QuickLinks.SingleAsync()).OpenCount = 9);
        Assert.Equal(before, (await _desk.Db.QuickLinks.AsNoTracking().SingleAsync()).ChangedAtUtc);
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync()).IsPinned = true);
        Assert.Equal(new(0, 1, 0, 0, 0, 0), await RunAsync());
        Assert.True((await _site.NotesAsync()).Single().IsPinned);
        Assert.Equal(9, (await _site.Db.QuickLinks.AsNoTracking().SingleAsync()).OpenCount);
    }

    [Fact]
    public async Task The_version_that_loses_can_be_taken_back()
    {
        await _site.AddAsync(NoteOf("A", "start"));
        await LinkedAsync();
        await _site.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "site");
        await Task.Delay(20);
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "desktop");
        Assert.Equal(new(0, 1, 0, 0, 1, 0), await RunAsync());
        Assert.Equal("desktop", (await _site.NotesAsync()).Single().Content);

        var conflict = (await _desk.Conflicts.ListAsync("an")).Single();
        Assert.Equal(("A", false), (conflict.Title, conflict.WasLocal));
        Assert.Equal("A", await _desk.Conflicts.TakeBackAsync("an", conflict.Id));
        Assert.Equal("site", (await _desk.NotesAsync()).Single().Content);
        // The one it replaced can be taken back in turn.
        Assert.True((await _desk.Conflicts.ListAsync("an")).Single().WasLocal);
        await RunAsync();
        Assert.Equal("site", (await _site.NotesAsync()).Single().Content);
    }

    [Fact]
    public async Task A_form_opened_before_a_sync_keeps_the_version_it_overwrites()
    {
        await _site.AddAsync(NoteOf("A", "start"));
        await LinkedAsync();
        var notes = new NoteService(_desk.Db, _desk.Log, _desk.Secrets, new TestTexts<ToolboxWeb.Web.SharedResource>(), _desk.Conflicts);
        var opened = (await _desk.NotesAsync()).Single();
        var form = new NoteFormViewModel { Id = opened.Id, Version = FormVersion.Of(opened), Title = "A", Content = "typed here", Format = NoteFormat.Text };

        // Pinning in between is no other text.
        await notes.TogglePinAsync("an", opened.Id);
        await _site.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "synced meanwhile");
        await RunAsync();
        _desk.Db.ChangeTracker.Clear();
        Assert.True((await notes.UpdateAsync("an", form)).KeptOther);
        Assert.Equal("typed here", (await _desk.NotesAsync()).Single().Content);
        _desk.Db.ChangeTracker.Clear();
        Assert.Equal("A", await _desk.Conflicts.TakeBackAsync("an", (await _desk.Conflicts.ListAsync("an"))[0].Id));
        Assert.Equal("synced meanwhile", (await _desk.NotesAsync()).Single().Content);

        opened = (await _desk.NotesAsync()).Single();
        Assert.False((await notes.UpdateAsync("an", new NoteFormViewModel { Id = opened.Id, Version = FormVersion.Of(opened), Title = "A", Content = "again", Format = NoteFormat.Text })).KeptOther);
    }

    [Fact]
    public async Task Built_in_prompts_of_both_sides_are_the_same_prompts()
    {
        foreach (var copy in new[] { _site, _desk })
        {
            await copy.AddAsync(Enumerable.Range(1, 7).Select(i => (object)new PromptTemplate { UserId = "an", Name = "Seed " + i, Content = "Text " + i, CreatedAt = DateTime.UtcNow.AddDays(copy == _site ? -9 : -1) }).ToArray());
        }

        await LinkAsync();
        Assert.False((await _sync.PreviewAsync("an", SyncDirection.Both)).Preview!.HasWork);
        Assert.Equal(Nothing, await RunAsync(confirm: true));
        Assert.Equal(7, await _desk.Db.PromptTemplates.CountAsync());
        await SameAsync();
    }

    [Fact]
    public async Task A_password_is_encrypted_again_with_the_keys_of_the_other_side()
    {
        var note = NoteOf("Server");
        note.Format = NoteFormat.Server;
        note.Server = new NoteServerConnection { Host = "db.test", Username = "sa", ProtectedPassword = _site.Secrets.Protect("an", "p@ss") };
        await _site.AddAsync(note);
        await LinkedAsync();
        var here = (await _desk.NotesAsync()).Single();
        Assert.Equal("p@ss", _desk.Secrets.Unprotect("an", here.Server.ProtectedPassword!));
        Assert.Null(_site.Secrets.Unprotect("an", here.Server.ProtectedPassword!));
        Assert.Equal(Nothing, await RunAsync());

        // Only the password changes.
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync()).Server.ProtectedPassword = _desk.Secrets.Protect("an", "new"));
        Assert.Equal(1, (await RunAsync()).Sent);
        Assert.Equal("new", _site.Secrets.Unprotect("an", (await _site.NotesAsync()).Single().Server.ProtectedPassword!));
    }

    [Fact]
    public async Task Over_a_line_that_is_not_private_a_password_stays_where_it_is()
    {
        _line.Private = false;
        var note = NoteOf("Server");
        note.Server = new NoteServerConnection { ProtectedPassword = _site.Secrets.Protect("an", "p@ss") };
        await _site.AddAsync(note);
        await LinkedAsync();
        Assert.Null((await _desk.NotesAsync()).Single().Server.ProtectedPassword);
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "edited");
        await RunAsync();
        var there = (await _site.NotesAsync()).Single();
        Assert.Equal(("edited", "p@ss"), (there.Content, _site.Secrets.Unprotect("an", there.Server.ProtectedPassword!)));
        Assert.Equal(Nothing, await RunAsync());
    }

    [Fact]
    public async Task Rules_for_AI_take_only_what_fits_every_computer()
    {
        await _site.AddAsync(new AiSettings { UserId = "an", Data = """{"enabled":true,"blockedProjects":["AA"],"dailyLimit":50,"maxParallel":3,"assistantAuto":true}""" });
        await _desk.AddAsync(new AiSettings { UserId = "an", Data = """{"enabled":false,"blockedProjects":["BB"],"dailyLimit":10,"sourceFolder":"D:\\Src","mcp":{"enabled":true,"toolsOff":[]}}""", UpdatedAt = DateTime.UtcNow.AddDays(-1) });
        await LinkedAsync();
        foreach (var copy in new[] { _site, _desk })
        {
            Assert.Equal(["AA", "BB"], (await copy.Records.ReadAsync("an")).Single(x => x.Kind == SyncKinds.AiRules).Ai!.BlockedProjects);
        }

        var here = (await _desk.Db.AiSettings.AsNoTracking().SingleAsync()).Data;
        Assert.Contains("\"enabled\":false", here);
        Assert.Contains("D:\\\\Src", here);
        Assert.Contains("\"dailyLimit\":50", here);
        Assert.DoesNotContain("sourceFolder", (await _site.Db.AiSettings.AsNoTracking().SingleAsync()).Data);
        Assert.Equal(Nothing, await RunAsync());
    }

    [Theory]
    [InlineData("before", "apply")]
    [InlineData("after", "apply")]
    [InlineData("before", "finish")]
    [InlineData("after", "finish")]
    public async Task A_sync_that_is_cut_off_goes_on_next_time(string when, string call)
    {
        await _site.AddAsync(NoteOf("A"), NoteOf("B"));
        await LinkedAsync();
        await _site.EditAsync(async db => (await db.Notes.SingleAsync(x => x.Title == "A")).Content = "site");
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync(x => x.Title == "B")).Content = "desktop");
        await _desk.AddAsync(NoteOf("New"));
        (_line.CutBefore, _line.CutAfter) = when == "before" ? (call, (string?)null) : (null, call);
        Assert.Equal(SyncErrors.Unreachable, (await _sync.RunAsync("an", SyncDirection.Both)).Error);
        Assert.Equal(SyncErrors.Unreachable, _sync.Link!.LastError);
        await RunAsync();
        await SameAsync();
        Assert.Equal(["site", "desktop", "text"], (await _site.NotesAsync()).Select(x => x.Content));
        Assert.Empty(await _desk.Conflicts.ListAsync("an"));
        Assert.Null(_sync.Link!.LastError);
    }

    [Fact]
    public async Task An_edit_on_the_site_during_a_sync_is_not_overwritten()
    {
        await _site.AddAsync(NoteOf("A", "start"));
        await LinkedAsync();
        await _desk.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "desktop");
        _line.AfterManifest = () => _site.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "site, just now");
        Assert.Equal(new(0, 0, 0, 0, 0, 1), await RunAsync());
        Assert.Equal("site, just now", (await _site.NotesAsync()).Single().Content);
        // Now both changed: the newer one wins and the other is kept.
        Assert.Equal(1, (await RunAsync()).Conflicts);
        await SameAsync();
    }

    [Fact]
    public async Task A_group_deleted_there_keeps_the_sub_note_added_here()
    {
        await _site.AddAsync(NoteOf("Group"));
        await LinkedAsync();
        await _site.EditAsync(async db => db.Notes.Remove(await db.Notes.SingleAsync()));
        await _desk.EditAsync(async db =>
        {
            db.Notes.Add(NoteOf("Sub", parent: await db.Notes.SingleAsync()));
            return 0;
        });
        await RunAsync();
        await SameAsync();
        Assert.Equal(["Group", "Sub"], (await _site.NotesAsync()).Select(x => x.Title));
    }

    [Fact]
    public async Task A_site_put_back_from_an_old_backup_does_not_delete_here()
    {
        await _site.AddAsync(NoteOf("Old"));
        await LinkedAsync();
        var putBack = _site.Remember();
        await _site.AddAsync(Enumerable.Range(1, 3).Select(i => (object)NoteOf("New " + i)).ToArray());
        await RunAsync();
        putBack();
        var run = await _sync.RunAsync("an", SyncDirection.Both);
        Assert.True(run.Preview!.Rewound);
        Assert.Equal(0, run.Preview.Deletes);
        Assert.Equal(3, (await RunAsync(confirm: true)).Sent);
        Assert.Equal(4, (await _site.NotesAsync()).Count);
        Assert.Equal(Nothing, await RunAsync());
    }

    [Fact]
    public async Task Many_deletions_wait_for_the_person()
    {
        await _site.AddAsync(Enumerable.Range(1, 10).Select(i => (object)NoteOf("N" + i)).ToArray());
        await LinkedAsync();
        await _site.EditAsync(async db =>
        {
            db.Notes.RemoveRange(await db.Notes.Take(5).ToListAsync());
            return 0;
        });
        var run = await _sync.RunAsync("an", SyncDirection.Both);
        Assert.True(run.Preview!.Large);
        Assert.Equal(10, (await _desk.NotesAsync()).Count);
        Assert.True(_sync.Link!.NeedsReview);

        // By the time it is confirmed even more would go: it asks again.
        await _site.EditAsync(async db =>
        {
            db.Notes.RemoveRange(await db.Notes.Take(2).ToListAsync());
            return 0;
        });
        Assert.Equal(7, (await _sync.RunAsync("an", SyncDirection.Both, run.Preview.Deletes)).Preview!.Deletes);
        Assert.Equal(7, (await _sync.RunAsync("an", SyncDirection.Both, 7)).Result!.DeletedHere);
        Assert.False(_sync.Link!.NeedsReview);
    }

    [Fact]
    public async Task One_way_syncs_do_not_touch_the_other_side()
    {
        await _site.AddAsync(NoteOf("A"));
        await LinkedAsync();
        await _site.AddAsync(NoteOf("Site"));
        await _desk.AddAsync(NoteOf("Desktop"));
        Assert.Equal(new(1, 0, 0, 0, 0, 0), await RunAsync(SyncDirection.Pull));
        Assert.Equal(["A", "Site"], (await _site.NotesAsync()).Select(x => x.Title));
        await _site.AddAsync(NoteOf("Site 2"));
        Assert.Equal(new(0, 1, 0, 0, 0, 0), await RunAsync(SyncDirection.Push));
        Assert.Equal(["A", "Desktop", "Site"], (await _desk.NotesAsync()).Select(x => x.Title));
        await RunAsync();
        await SameAsync();
    }

    [Fact]
    public async Task Another_account_is_neither_read_nor_written()
    {
        await _site.AddAsync(NoteOf("Mine"), new Note { UserId = "binh", Title = "Not mine", Content = "secret" });
        await LinkAsync();
        Assert.DoesNotContain((await _sync.PreviewAsync("an", SyncDirection.Both)).Preview!.Lines, x => x.Title == "Not mine");
        await RunAsync(confirm: true);
        Assert.Equal("Mine", (await _desk.NotesAsync()).Single().Title);

        // The key of somebody else's note, sent as if it were one's own.
        var other = (await _site.NotesAsync("binh")).Single();
        var (device, _) = await _site.Devices.FindAsync(TokenOf(), "device-1");
        var item = new SyncItem { Kind = SyncKinds.Note, Key = other.SyncId.ToString("d"), Note = new NoteContent(null, "Taken over", "x", null, false, NoteFormat.Text, null, null, null, null, DateTime.UtcNow, null) };
        await _site.Server.ApplyAsync(device!, new SyncApplyRequest([new SyncUpsert(item, null)], [], []), true);
        Assert.Equal("Not mine", (await _site.NotesAsync("binh")).Single().Title);
    }

    private string TokenOf()
    {
        var protector = Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.CreateProtector(_desk.Protection, "Toolkit.Desktop.SyncToken.v1");
        return Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Unprotect(protector, _sync.Link!.ProtectedToken);
    }

    [Fact]
    public async Task What_does_not_belong_in_the_database_is_refused()
    {
        await LinkedAsync();
        await _desk.AddAsync(new QuickLink { UserId = "an", Title = "Bad", Url = "javascript:alert(1)" });
        Assert.Equal(new(0, 0, 0, 0, 0, 1), await RunAsync());
        Assert.Empty(await _site.Db.QuickLinks.ToListAsync());
    }

    [Fact]
    public async Task A_link_is_for_one_computer_and_a_short_time()
    {
        Assert.Equal(SyncErrors.BadCode, await _sync.LinkAsync("nothing"));
        var code = await _site.Devices.AddAsync("an", "Laptop", "http://localhost:1023");
        var token = SyncLinkCode.Read(" " + code!.Insert(20, "\r\n"))!.Value.Token;
        Assert.Equal(SyncErrors.Token, (await _site.Devices.FindAsync(token + "0", "device-1")).Refused);
        Assert.NotNull((await _site.Devices.FindAsync(token, "device-1")).Device);
        Assert.Equal(SyncErrors.Token, (await _site.Devices.FindAsync(token, "device-2")).Refused);
        Assert.NotEqual(token, (await _site.Db.SyncDevices.AsNoTracking().SingleAsync()).TokenHash);

        var late = SyncLinkCode.Read(await _site.Devices.AddAsync("an", "Late", "http://localhost:1023"))!.Value.Token;
        await _site.Db.SyncDevices.Where(x => x.Name == "Late").ExecuteUpdateAsync(x => x.SetProperty(d => d.CreatedAt, DateTime.UtcNow.AddMinutes(-16)));
        Assert.Equal(SyncErrors.Expired, (await _site.Devices.FindAsync(late, "device-3")).Refused);
        Assert.Equal("Laptop", (await _site.Devices.ListAsync("an")).Single().Name);
    }

    [Fact]
    public async Task A_removed_computer_is_refused_at_once_and_keeps_its_data()
    {
        await _site.AddAsync(NoteOf("A"));
        await LinkedAsync();
        await _site.Devices.RemoveAsync("an", (await _site.Devices.ListAsync("an")).Single().Id);
        Assert.Equal(SyncErrors.Token, (await _sync.RunAsync("an", SyncDirection.Both)).Error);
        Assert.Single(await _desk.NotesAsync());

        // Linked again: nothing is doubled and nothing is deleted, and this first sync is backed up on its own.
        await _site.AddAsync(NoteOf("B"));
        await LinkAsync();
        Assert.Equal(new(1, 0, 0, 0, 0, 0), await RunAsync(confirm: true));
        Assert.Equal(2, (await _desk.Backups.ListAsync("an")).Count(x => x.Reason == BackupReasons.FirstSync));
    }

    [Fact]
    public async Task An_ended_license_does_not_sync()
    {
        await LinkAsync();
        Assert.Equal(SyncErrors.License, (await _desk.Client(_site, _line, DeviceLicenseState.Expired).RunAsync("an", SyncDirection.Both, 0)).Error);
    }

    [Fact]
    public async Task A_replaced_account_is_shown_before_it_spreads()
    {
        await _site.AddAsync(NoteOf("A", "monday"));
        await LinkedAsync();
        var backup = await _site.Backups.CreateAsync("an", BackupReasons.Manual);
        await _site.EditAsync(async db => (await db.Notes.SingleAsync()).Content = "tuesday");
        await RunAsync();
        await _site.Backups.RestoreAsync("an", (await _site.Backups.OpenAsync("an", backup.Id))!.Items, RestoreMode.Replace);
        Assert.False((await _sync.RunAsync("an", SyncDirection.Both)).Done);
        await RunAsync(confirm: true);
        Assert.Equal("monday", (await _desk.NotesAsync()).Single().Content);
    }

    [Fact]
    public async Task What_the_site_asks_for_is_fetched_and_answered()
    {
        await _site.AddAsync(NoteOf("A"));
        await LinkedAsync();
        var device = (await _site.Devices.ListAsync("an")).Single();
        Assert.True(await _site.Devices.AskAsync("an", device.Id, SyncRequestKinds.Both, null));
        Assert.True(await _site.Devices.AskAsync("an", device.Id, SyncRequestKinds.Pull, null));
        Assert.False(await _site.Devices.AskAsync("binh", device.Id, SyncRequestKinds.Pull, null));
        var (asked, _) = await _sync.AskSiteAsync((site, ct) => site.AskedAsync(ct));
        // The later one replaced the one still waiting.
        Assert.Equal(SyncRequestKinds.Pull, asked!.Single().Kind);
        await _sync.AskSiteAsync(async (site, ct) =>
        {
            await site.AnswerAsync(asked![0].Id, new SyncAnswer(SyncOutcomes.Done), ct);
            return "";
        });
        Assert.Empty((await _sync.AskSiteAsync((site, ct) => site.AskedAsync(ct))).Value!);
        Assert.Equal(SyncOutcomes.Done, (await _site.Devices.ListAsync("an")).Single().LastRequest!.Outcome);
    }

    [Fact]
    public async Task Photos_travel_and_old_ones_go()
    {
        async Task PutAsync(SyncCopy copy, string text)
        {
            var folder = Path.Combine(copy.Storage.UploadsPath, "images", "profile", "an");
            Directory.CreateDirectory(folder);
            var name = $"avatar-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.png";
            await File.WriteAllTextAsync(Path.Combine(folder, name), text);
            await copy.EditAsync(async db => (await db.Users.SingleAsync(x => x.Id == "an")).AvatarUrl = "/uploads/images/profile/an/" + name);
        }

        await PutAsync(_site, "one");
        await LinkedAsync();
        await PutAsync(_site, "two");
        Assert.Equal(1, (await RunAsync()).Received);
        await SameAsync();
        Assert.Equal("two", await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(_desk.Storage.UploadsPath, "images", "profile", "an")).Single()));
    }
}
