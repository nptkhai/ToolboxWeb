using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ToolboxWeb.Web.Controllers;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Tests;

/// <summary>The AI work screen's service on a made-up workspace: whose folder it is, what it hands out, and that it leaves the files alone.</summary>
public sealed class AgentWorkServiceTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-agents-").FullName;
    private readonly FakeGit _git = new();

    public AgentWorkServiceTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
        Directory.CreateDirectory(Path.Combine(_root, "app", ".git"));
        Issue("ABC-1", "Ready for approval", "Pending", @"app\Forms\One.cs", @"app\Forms\Both.cs");
        Issue("ABC-2", "Ready for approval", "Pending", @"app\Forms\Both.cs");
        Issue("ABC-3", "Done", "Done", @"app\Forms\Both.cs");
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "secret");
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Issue(string key, string step3, string step5, params string[] scope)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "TASK", "issues", "ABC", key)).FullName;
        File.WriteAllText(Path.Combine(folder, DossierReader.LogFile), $"- Source scope: app\n\n| Step | Status | Completed at | Result |\n|---|---|---|---|\n| 2 - Impact | Done | | |\n| 3 - Planning | {step3} | | |\n| 5 - Verification | {step5} | | |\n\n## Scope And Changes\n\n- Actual changed files: `app\\Forms\\Extra.cs`\n");
        File.WriteAllText(Path.Combine(folder, DossierReader.PlanFile), $"## Scope Lock\n\n### Allowed Changes\n\n| Repository path | Symbol | Change |\n|---|---|---|\n{string.Join('\n', scope.Select(x => $"| `{x}` | - | - |"))}\n");
        File.WriteAllBytes(Path.Combine(folder, "picture.png"), [1, 0, 2]);
    }

    private AppModeInfo Mode => AppModeInfo.Create(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = Path.Combine(_root, "data") }).Build(), _root);

    private AgentWorkService Service(AiAccess access) => new(Rules(access), access, new AgentWorkspace(), new DossierStore(Mode), new AgentHookSetup(Mode, new ConfigurationBuilder().Build(), Microsoft.Extensions.Logging.Abstractions.NullLogger<AgentHookSetup>.Instance), _git, new TestTexts<ToolboxWeb.Web.SharedResource>());

    private AiConnectionService Rules(AiAccess access) =>
        new(_db, new TestAccess.JiraPerson(), new AiSecretProtector(new EphemeralDataProtectionProvider()), null!, new AiCliPrograms(_ => []), access, new NoOpActivityLogService(), new TestTexts<ToolboxWeb.Web.SharedResource>());

    private static async Task<string> RefusedAsync(Func<Task> work) => (await Assert.ThrowsAsync<AiUserException>(work)).Message;

    [Fact]
    public async Task The_folder_is_remembered_and_the_other_rules_stay()
    {
        await Rules(TestAccess.Desktop()).SaveRulesAsync(new AiRules { Enabled = true, DailyLimit = 7 });
        var service = Service(TestAccess.Desktop());
        Assert.Null(await service.GetWorkspaceAsync());
        Assert.Equal("AgentWork.Error.NoFolder", await RefusedAsync(() => service.ListAsync(null)));

        await service.SaveWorkspaceAsync(Path.Combine(_root, "TASK"));
        Assert.Equal(_root, await service.GetWorkspaceAsync());
        // Saving the AI settings form, which does not know the folder, keeps it.
        await Rules(TestAccess.Desktop()).ChangeRulesAsync(new AiRules { DailyLimit = 9 });
        var rules = await Rules(TestAccess.Desktop()).GetRulesAsync();
        Assert.Equal((_root, true, 9), (rules.AgentWorkspace, rules.Enabled, rules.DailyLimit));
    }

    [Fact]
    public async Task Files_of_the_person_get_a_name_of_their_own_and_programs_are_refused()
    {
        var service = Service(TestAccess.Desktop());
        await service.SaveWorkspaceAsync(_root);
        static Microsoft.AspNetCore.Http.IFormFile File(string name, string text = "a,b") => new Microsoft.AspNetCore.Http.FormFile(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), 0, System.Text.Encoding.UTF8.GetByteCount(text), "files", name);
        Assert.Equal(["kq.csv"], await service.AttachAsync("ABC-1", [File("kq.csv", "one")]));
        Assert.Equal(["kq (2).csv", "anh.png"], await service.AttachAsync("ABC-1", [File("kq.csv", "two"), File(@"C:\Users\an\anh.png")]));
        var folder = Path.Combine(_root, "TASK", "issues", "ABC", "ABC-1", "attachments");
        Assert.Equal("one", System.IO.File.ReadAllText(Path.Combine(folder, "kq.csv")));
        foreach (var files in new Microsoft.AspNetCore.Http.IFormFile[][] { [], [File("run.EXE")], [File("a.csv"), File("b.ps1")], [File("empty.csv", "")] })
        {
            await Assert.ThrowsAsync<AiUserException>(() => service.AttachAsync("ABC-1", files));
        }

        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Equal(3, (await service.GetAsync("ABC-1")).Attachments.Count);
        Assert.Equal(Path.Combine(folder, "anh.png"), await service.PictureAsync("ABC-1", "anh.png"));
        foreach (var name in new[] { "kq.csv", @"..\picture.png", "none.png" })
        {
            await Assert.ThrowsAsync<AiUserException>(() => service.PictureAsync("ABC-1", name));
        }
    }

    [Fact]
    public async Task A_folder_without_issues_is_not_taken()
    {
        var service = Service(TestAccess.Desktop());
        Assert.Equal("AgentWork.Error.NoIssues", await RefusedAsync(() => service.SaveWorkspaceAsync(Path.Combine(_root, "app"))));
        Assert.Equal("AgentWork.Error.Folder", await RefusedAsync(() => service.SaveWorkspaceAsync(Path.GetPathRoot(_root))));
        Assert.Null(await service.GetWorkspaceAsync());
    }

    [Fact]
    public async Task A_server_has_no_workspace_even_when_one_is_stored()
    {
        await Service(TestAccess.Desktop()).SaveWorkspaceAsync(_root);
        var server = Service(TestAccess.Server(new AiOptions()));
        Assert.Null(await server.GetWorkspaceAsync());
        Assert.Equal("AgentWork.Error.Folder", await RefusedAsync(() => server.SaveWorkspaceAsync(_root)));
        Assert.Equal("AgentWork.Error.NoFolder", await RefusedAsync(() => server.GetAsync("ABC-1")));
        Assert.True(typeof(AgentWorkController).IsDefined(typeof(AiLocalOnlyAttribute), inherit: true));
        Assert.True(typeof(AgentWorkController).IsDefined(typeof(NotInWebModeAttribute), inherit: true));
    }

    [Fact]
    public async Task The_rows_come_only_when_something_changed()
    {
        var service = Service(TestAccess.Desktop());
        await service.SaveWorkspaceAsync(_root);
        var first = await service.ListAsync(null);
        Assert.Equal(["ABC-1", "ABC-2", "ABC-3"], first.Rows!.Select(x => x.Key));
        Assert.Equal(["unknown", "unknown", "done", "ready", "unknown", "pending"], first.Rows![0].Steps);
        Assert.Null((await service.ListAsync(first.Stamp)).Rows);
        Issue("ABC-2", "Blocked by Human Gate", "Pending");
        Assert.Equal("blocked", (await service.ListAsync(first.Stamp)).Rows![1].Steps[3]);
    }

    [Theory]
    [InlineData(@"..\..\..\..\secret.txt")]
    [InlineData(@"..\ABC-2\03-execution-log.md")]
    [InlineData("picture.png")]
    [InlineData("none.md")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Only_texts_of_the_issues_own_folder_are_read(string? name)
    {
        var service = Service(TestAccess.Desktop());
        await service.SaveWorkspaceAsync(_root);
        Assert.Equal("AgentWork.Error.File", await RefusedAsync(() => service.ReadFileAsync("ABC-1", name)));
        Assert.Contains("Source scope", (await service.ReadFileAsync("ABC-1", DossierReader.LogFile)).Text);
        Assert.Equal("AgentWork.Error.NotFound", await RefusedAsync(() => service.ReadFileAsync("../ABC-1", DossierReader.LogFile)));
    }

    [Fact]
    public async Task Changes_are_held_against_the_scope_and_against_other_open_issues()
    {
        var service = Service(TestAccess.Desktop());
        await service.SaveWorkspaceAsync(_root);
        _git.Files = ["Forms/One.cs", "Forms/Both.cs", "Forms/Extra.cs"];
        var repo = Assert.Single(await service.GetChangesAsync("ABC-1"));

        // Asked for the files of the scope and those the log names, in the repository's own folder.
        Assert.Equal((Path.Combine(_root, "app"), "ABC-1"), (_git.Repository, _git.Key));
        Assert.Equal([@"Forms\One.cs", @"Forms\Both.cs", @"Forms\Extra.cs"], _git.Asked);
        // ABC-3 has the file in its scope too, but it is verified.
        Assert.Equal([("Forms/One.cs", true, ""), ("Forms/Both.cs", true, "ABC-2"), ("Forms/Extra.cs", false, "")], repo.Files.Select(x => (x.File.Path, x.InScope!.Value, string.Join(',', x.Shared))));
    }

    [Fact]
    public async Task Looking_at_an_issue_changes_no_file()
    {
        var service = Service(TestAccess.Desktop());
        List<(string, long, DateTime)> Files() => new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories).Select(x => (x.FullName, x.Length, x.LastWriteTimeUtc)).Order().ToList();
        var before = Files();
        await service.SaveWorkspaceAsync(_root);
        await service.ListAsync(null);
        await service.GetAsync("ABC-1");
        await service.ReadFileAsync("ABC-1", DossierReader.PlanFile);
        await service.GetChangesAsync("ABC-1");
        Assert.Equal(before, Files());
    }

    private const string Question = "#### DEC-01 - One\n\n- Proposed/default: Yes.\n\n| Status | Confirm | User response / note |\n|---|---|---|\n| Open | [ ] | |\n";
    private const string TestCases = "| ID | Executor | Steps | Expected | Status | Evidence |\n|---|---|---|---|---|---|\n| TC-01 | User | Open | Shown | Not run | |\n";

    private async Task<(AgentWorkService Service, string Folder)> WithQuestionAsync()
    {
        var folder = Path.Combine(_root, "TASK", "issues", "ABC", "ABC-1");
        File.WriteAllText(Path.Combine(folder, DossierReader.PlanFile), Question);
        File.WriteAllText(Path.Combine(folder, DossierReader.TestsFile), TestCases);
        var service = Service(TestAccess.Desktop());
        await service.SaveWorkspaceAsync(_root);
        return (service, folder);
    }

    private static AgentWorkAnswersRequest Answers(AgentWorkDetail detail, string? choice, string? note = null) => new()
    {
        Key = detail.Row.Key,
        Version = detail.Versions[DossierReader.PlanFile],
        Answers = [new AgentWorkAnswer { Id = "DEC-01", Line = detail.Dossier.Decisions.Single().Line, Choice = choice, Note = note }]
    };

    [Theory]
    [InlineData("yes", "ignored", "| Open | [x] |  |")]
    [InlineData("add", " more ", "| Open | [x] | more |")]
    [InlineData("other", "B", "| Open | [ ] | B |")]
    [InlineData("na", "one group", "| Open | [ ] | Không áp dụng: one group |")]
    public async Task An_answer_is_written_as_the_workflow_reads_it(string choice, string note, string line)
    {
        var (service, folder) = await WithQuestionAsync();
        var detail = await service.GetAsync("ABC-1");
        var preview = await service.AnswerAsync(Answers(detail, choice, note), write: false);
        Assert.Equal((line, Question), (Assert.Single(preview).After, File.ReadAllText(Path.Combine(folder, DossierReader.PlanFile))));
        Assert.Empty((await service.GetAsync("ABC-1")).Copies);

        Assert.Equal(preview, await service.AnswerAsync(Answers(detail, choice, note), write: true));
        Assert.Equal(Question.Replace("| Open | [ ] | |", line), File.ReadAllText(Path.Combine(folder, DossierReader.PlanFile)));
        var now = await service.GetAsync("ABC-1");
        Assert.Equal((0, 1), (now.Row.Waiting, now.Row.Unsettled));

        // The page still has the old file: nothing is written over the new one.
        Assert.Equal("AgentWork.Error.Write.Changed()", await RefusedAsync(() => service.AnswerAsync(Answers(detail, "yes"), write: true)));
        await service.RestoreAsync(new AgentWorkRestoreRequest { Key = "ABC-1", Version = now.Versions[DossierReader.PlanFile], Name = Assert.Single(now.Copies).Name });
        Assert.Equal(Question, File.ReadAllText(Path.Combine(folder, DossierReader.PlanFile)));
    }

    [Fact]
    public async Task What_the_workflow_could_not_use_is_not_written()
    {
        var (service, folder) = await WithQuestionAsync();
        var detail = await service.GetAsync("ABC-1");
        foreach (var choice in new[] { "add", "other", "na" })
        {
            Assert.Equal("AgentWork.Error.Write.Note(DEC-01)", await RefusedAsync(() => service.AnswerAsync(Answers(detail, choice, "  "), write: true)));
        }

        Assert.Equal("AgentWork.Error.Write.Form(DEC-01)", await RefusedAsync(() => service.AnswerAsync(Answers(detail, "maybe"), write: true)));
        Assert.StartsWith("AgentWork.Error.Write.Long(DEC-01", await RefusedAsync(() => service.AnswerAsync(Answers(detail, "other", new string('x', 4001)), write: true)));
        Assert.Equal("AgentWork.Error.Write.Changed", await RefusedAsync(() => service.AnswerAsync(new AgentWorkAnswersRequest { Key = "ABC-1" }, write: true)));
        Assert.Equal("AgentWork.Error.Write.Reason(TC-01)", await RefusedAsync(() => service.SaveResultAsync(new AgentWorkResultRequest { Key = "ABC-1", Id = "TC-01", Line = 3 })));

        // An issue with two folders: which one is right is not for Toolkit to say.
        Directory.CreateDirectory(Path.Combine(_root, "TASK", "ABC-1"));
        File.Copy(Path.Combine(folder, DossierReader.PlanFile), Path.Combine(_root, "TASK", "ABC-1", DossierReader.PlanFile));
        Assert.Equal("AgentWork.Error.Write.TwoFolders", await RefusedAsync(() => service.AnswerAsync(Answers(detail, "yes"), write: true)));
        Assert.Equal((Question, TestCases), (File.ReadAllText(Path.Combine(folder, DossierReader.PlanFile)), File.ReadAllText(Path.Combine(folder, DossierReader.TestsFile))));
    }

    [Fact]
    public async Task A_test_result_is_written_and_counted()
    {
        var (service, folder) = await WithQuestionAsync();
        var detail = await service.GetAsync("ABC-1");
        await service.SaveResultAsync(new AgentWorkResultRequest { Key = "ABC-1", Version = detail.Versions[DossierReader.TestsFile], Id = "TC-01", Line = 3, Passed = false, Note = "Không hiện" });
        Assert.Contains("| Failed | User ", File.ReadAllText(Path.Combine(folder, DossierReader.TestsFile)));
        var now = await service.GetAsync("ABC-1");
        Assert.Equal((1, 0, 1), (now.Row.Mine, now.Row.MinePassed, now.Row.MineFailed));
        Assert.Equal(DossierReader.TestsFile, Assert.Single(now.Copies).File);
    }

    private sealed class FakeGit : IGitReader
    {
        public string[] Files { get; set; } = [];
        public string? Repository { get; private set; }
        public string? Key { get; private set; }
        public IReadOnlyList<string> Asked { get; private set; } = [];

        public Task<GitStatus?> StatusAsync(string repository, CancellationToken cancellationToken) => Task.FromResult<GitStatus?>(null);

        public Task<GitChanges> ReadAsync(string repository, IReadOnlyList<string> files, string issueKey, CancellationToken cancellationToken)
        {
            (Repository, Asked, Key) = (repository, files, issueKey);
            return Task.FromResult(new GitChanges("main", Files.Select(x => new GitFile(x, "changed", 1, 0, false, false, [new GitLine("+", "x")])).ToList(), []));
        }
    }
}
