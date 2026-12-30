using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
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

/// <summary>
/// Runs of the AI from the order to the report: tests/FakeCli plays Claude Code and asks the guard
/// over real HTTP, on the real migrations and a real git repository.
/// </summary>
public sealed class AgentRunTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-run-").FullName;
    private readonly Notices _notices = new();
    private WebApplication _app = null!;

    private string Work => Path.Combine(_root, "work");

    public async Task InitializeAsync()
    {
        Write("app/Forms/A.cs", "1");
        Write("app/Forms/B.cs", "1");
        Write("AGENTS.md", "rules");
        Write("TASK/prompts/05-verification.md", "check");
        Issue("ABC-1", locked: false);
        Issue("ABC-2", locked: true);
        foreach (var args in new[] { new[] { "init", "-q", "-b", "main" }, ["add", "."], ["-c", "user.name=x", "-c", "user.email=x@example.local", "commit", "-q", "-m", "start"] })
        {
            using var git = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = Path.Combine(Work, "app"), RedirectStandardError = true })!;
            await git.WaitForExitAsync();
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = Path.Combine(_root, "data"), ["Desktop:ClaudeFolder"] = Path.Combine(_root, "claude") });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var services = builder.Services;
        // A file, as in the app: runs and requests work side by side, each with a connection of its own.
        services.AddDbContext<ApplicationDbContext>(x => x.UseSqlite($"Data Source={Path.Combine(_root, "app.db")};Pooling=False"));
        services.AddHttpContextAccessor();
        services.AddSingleton<ICurrentUserService>(new TestAccess.JiraPerson());
        services.AddSingleton(typeof(IStringLocalizer<>), typeof(TestTexts<>));
        services.AddSingleton(TestAccess.Desktop());
        services.AddSingleton(AppModeInfo.Create(builder.Configuration, _root));
        services.AddScoped<IAiConnectionService>(x => new AiConnectionService(x.GetRequiredService<ApplicationDbContext>(), x.GetRequiredService<ICurrentUserService>(), new AiSecretProtector(new EphemeralDataProtectionProvider()), null!, new AiCliPrograms(_ => []), TestAccess.Desktop(), new NoOpActivityLogService(), new TestTexts<ToolboxWeb.Web.SharedResource>()));
        services.AddSingleton<IAiCliPrograms>(new Programs());
        services.AddSingleton<AgentWorkspace>().AddSingleton<DossierStore>().AddSingleton<IGitReader, GitReader>().AddSingleton<AgentHookSetup>().AddSingleton<AgentLive>().AddSingleton<IAgentNotifier>(_notices);
        services.AddSingleton<AgentRunProgram>().AddSingleton<WorkspacePictures>().AddSingleton<AgentRunBackup>().AddSingleton<AgentRunWorker>().AddSingleton<IDeviceOwnerService>(new Owner());
        services.AddScoped<IAgentSessionService, AgentSessionService>().AddScoped<IAgentRunService, AgentRunService>().AddSingleton<GitWorktrees>().AddScoped<IAgentBranchService, AgentBranchService>();
        services.AddScoped<IAgentWorkService>(x => new AgentWorkService(x.GetRequiredService<IAiConnectionService>(), TestAccess.Desktop(), x.GetRequiredService<AgentWorkspace>(), x.GetRequiredService<DossierStore>(), x.GetRequiredService<AgentHookSetup>(), x.GetRequiredService<IGitReader>(), new TestTexts<ToolboxWeb.Web.SharedResource>()));
        _app = builder.Build();
        _app.UseMiddleware<AgentRunGateMiddleware>();
        await _app.StartAsync();
        _app.Services.GetRequiredService<AgentHookSetup>().ListenAt(Address);
        await InAsync(async x =>
        {
            var db = x.GetRequiredService<ApplicationDbContext>();
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlAsync($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
            await x.GetRequiredService<IAiConnectionService>().SaveRulesAsync(new AiRules { AgentWorkspace = Work, AgentParallel = 1, AgentSplit = new() { ["app"] = false } });
            return 0;
        });
    }

    public async Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("FAKE_RUN", null);
        await Worker.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private string Address => _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    private AgentRunWorker Worker => _app.Services.GetRequiredService<AgentRunWorker>();

    private async Task<T> InAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _app.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private void Write(string path, string text)
    {
        var full = Path.Combine(Work, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Issue(string key, bool locked)
    {
        Write($"TASK/issues/ABC/{key}/01-requirement.md", "## Metadata\n\n- Source scope: app\n");
        Write($"TASK/issues/ABC/{key}/02-analysis-and-plan.md", "## Decision Record\n\n- Decision Record confirmation hash: " + new string('a', 64) + "\n" + (locked ? "\n## Scope Lock\n\n### Allowed Changes\n\n| Repository path | Symbol |\n|---|---|\n| `app\\Forms\\A.cs` | - |\n" : string.Empty));
        Write($"TASK/issues/ABC/{key}/03-execution-log.md", "- Source scope: app\n\n| Step | Status |\n|---|---|\n| 1 - A | Done |\n| 2 - B | Done |\n| 3 - C | Ready for approval |\n| 4 - D | Pending |\n");
    }

    private static void Play(params object[] steps) => Environment.SetEnvironmentVariable("FAKE_RUN", JsonSerializer.Serialize(steps));

    private object Writing(string tool, string path, string text = "2") => tool == "Bash"
        ? new { tool, input = new { command = $"python change.py {Path.GetFileName(path)}" }, writes = Path.Combine(Work, path), text }
        : new { tool, input = (object)new { file_path = Path.GetFullPath(Path.Combine(Work, path)), content = text }, writes = Path.Combine(Work, path), text };

    private Task<int> StartAsync(string key, string steps, string? question = null, params string[] sources) =>
        InAsync(x => x.GetRequiredService<IAgentRunService>().StartAsync(new AgentWorkRunRequest { Key = key, Steps = steps, Question = question, Sources = [.. sources] }));

    private async Task<AgentWorkRun> RunAsync(int id) => (await InAsync(x => x.GetRequiredService<IAgentRunService>().GetRunsAsync())).Single(x => x.Id == id);

    private async Task<AgentWorkRun> UntilAsync(int id, Func<AgentWorkRun, bool> isThere)
    {
        var limit = Stopwatch.StartNew();
        while (true)
        {
            var run = await RunAsync(id);
            if (isThere(run))
            {
                return run;
            }

            Assert.True(limit.Elapsed < TimeSpan.FromSeconds(40), $"The run stands at {run.State} {run.Reason} {run.Answer}");
            await Task.Delay(40);
        }
    }

    private Task<AgentWorkRun> OverAsync(int id) => UntilAsync(id, x => AgentRunStates.IsOver(x.State));

    private Task<bool> ReplyAsync(AgentWorkRun run, bool allow, string? answer = null) => InAsync(x =>
    {
        x.GetRequiredService<IAgentRunService>().Reply(new AgentWorkReplyRequest { Run = run.Id, Id = run.Request!.Id, Allow = allow, Answers = run.Request.Questions.ToDictionary(y => y.Question, _ => answer ?? string.Empty) });
        return Task.FromResult(true);
    });

    [Fact]
    public async Task A_run_stays_in_the_issues_folder_and_what_slipped_through_is_told()
    {
        Play(
            Writing("Write", "TASK/issues/ABC/ABC-1/05-handover.md"),
            Writing("Edit", "app/Forms/A.cs"),
            Writing("Bash", "app/Forms/B.cs"),
            new { tool = "Bash", input = new { command = "git push" } },
            new { tool = "AskUserQuestion", input = new { questions = new[] { new { question = "Chạy test nào?", header = "Test", multiSelect = false, options = new[] { new { label = "Tất cả", description = "Lâu" } } } } } },
            new { tool = "PowerShell", input = new { command = "Remove-Item app/Forms/A.cs" }, writes = Path.Combine(Work, "app/Forms/A.cs"), text = "gone" });
        var id = await StartAsync("abc-1", "5");
        var asking = await UntilAsync(id, x => x.Request is not null);
        Assert.Equal((AgentRunStates.Running, "Chạy test nào?", "Tất cả", string.Empty), (asking.State, asking.Request!.Questions.Single().Question, asking.Request.Questions.Single().Options.Single().Label, asking.Request.Tool));
        await ReplyAsync(asking, true, "Chỉ test xuất Excel");

        var wanting = await UntilAsync(id, x => x.Request?.Tool == "PowerShell");
        Assert.Equal("Remove-Item app/Forms/A.cs", wanting.Request!.Text);
        await ReplyAsync(wanting, false);

        var run = await OverAsync(id);
        Assert.Equal((AgentRunStates.Done, null, "app ABC-1 Bước 5"), (run.State, run.Reason, run.Command));
        Assert.Equal(["app ABC-1 Bước 5", "Write: ", "Edit: deny", "Bash: ", "Bash: deny", "AskUserQuestion: allow {\"Chạy test nào?\":\"Chỉ test xuất Excel\"}", "PowerShell: deny"], JsonFree(run.Answer).Split('\n'));
        Assert.Equal(("1", "2"), (File.ReadAllText(Path.Combine(Work, "app/Forms/A.cs")), File.ReadAllText(Path.Combine(Work, "app/Forms/B.cs"))));
        Assert.Equal([new WorkspaceChange("app", "Forms/B.cs", "outside", "changed", true)], run.Report!.Changes);
        Assert.Equal([@"Edit: app\Forms\A.cs", "Bash: git push", "PowerShell: Remove-Item app/Forms/A.cs"], run.Report.Denied);
        Assert.Contains(_notices.Posted, x => x.Kind == "run.outside");
        // The copies from before: the issue and the rules.
        Assert.True(File.Exists(Path.Combine(run.Report.Backup, "issue", "02-analysis-and-plan.md")) && File.Exists(Path.Combine(run.Report.Backup, "rules", "AGENTS.md")));
        Assert.False(File.Exists(Path.Combine(run.Report.Backup, "issue", "05-handover.md")));

        // The timeline knows the run like any other session.
        var timeline = await InAsync(x => x.GetRequiredService<IAgentSessionService>().GetTimelineAsync("ABC-1"));
        Assert.Equal(["prompt", "edit", "run", "ask", "run", "stop"], timeline.Select(x => x.Kind));
    }

    private static string JsonFree(string text) => System.Text.RegularExpressions.Regex.Unescape(text);

    [Fact]
    public async Task The_question_of_Step_1_was_answered_when_the_run_was_started()
    {
        var ask = new { tool = "AskUserQuestion", input = new { questions = new[] { new { question = "Ngoài nội dung Jira ABC-9, anh/chị có câu hỏi nào cần kiểm tra thêm không?", header = "Câu hỏi", options = new[] { new { label = "Không có câu hỏi", description = "" }, new { label = "Có, nhập ở tin nhắn tiếp theo", description = "" } } } } } };
        Play(ask);
        // An issue without a folder yet: Step 1 makes it.
        Assert.Contains("Không có câu hỏi\"}", JsonFree((await OverAsync(await StartAsync("ABC-9", "1,2,3", null, "app"))).Answer));
        var run = await OverAsync(await StartAsync("ABC-9", "1,2,3", "Có đổi màn B không?", "app"));
        Assert.Equal((AgentRunStates.Done, "app ABC-9 Bước 1,2,3"), (run.State, run.Command));
        Assert.Contains("Có đổi màn B không?", JsonFree(run.Answer));
        Assert.DoesNotContain("Có đổi màn B", JsonSerializer.Serialize(await InAsync(x => x.GetRequiredService<ApplicationDbContext>().AgentRuns.AsNoTracking().ToListAsync())));
    }

    [Fact]
    public async Task Code_is_written_in_the_approved_files_only()
    {
        Assert.Equal("AgentWork.Error.Run.NotLocked(ABC-1)", (await Assert.ThrowsAsync<AiUserException>(() => StartAsync("ABC-1", "4 approve"))).Message);
        Write("app/Forms/A.cs", "not committed yet");
        Play(Writing("Edit", "app/Forms/A.cs"), Writing("Edit", "app/Forms/B.cs"));
        var run = await OverAsync(await StartAsync("ABC-2", "4 approve"));
        Assert.Equal("app ABC-2 Bước 4 approve\nEdit: \nEdit: deny", run.Answer);
        Assert.Equal([new WorkspaceChange("app", "Forms/A.cs", "scope", "changed", false)], run.Report!.Changes);
        Assert.Equal("not committed yet", File.ReadAllText(Path.Combine(run.Report.Backup, "source", "app", "Forms", "A.cs")));
        Assert.DoesNotContain(_notices.Posted, x => x.Kind == "run.outside");
    }

    private Task<int> FollowAsync(string key, string steps, string? workflow = null, string? question = null, int count = 9) =>
        InAsync(x => x.GetRequiredService<IAgentRunService>().StartAsync(new AgentWorkRunRequest { Key = key, Steps = steps, Workflow = workflow, Question = question, Count = count, Sources = ["app"] }));

    private object Logging(string key, string steps) => Writing("Write", $"TASK/issues/ABC/{key}/03-execution-log.md", "- Source scope: app\n\n| Step | Status |\n|---|---|\n" + string.Concat(steps.Select((x, n) => $"| {n + 1} - X | {(x == 'd' ? "Done" : x == 'r' ? "Ready for approval" : "Pending")} |\n")));

    [Fact]
    public async Task After_the_code_the_check_follows_by_itself_and_goes_before_the_others()
    {
        Play(new { tool = "sleep" });
        var busy = await StartAsync("ABC-1", "5");
        await UntilAsync(busy, x => x.Answer == "sleeping");
        Play(Logging("ABC-2", "ddrdp"));
        var code = await FollowAsync("ABC-2", "4 approve");
        var other = await StartAsync("ABC-9", "1", null, "app");
        await InAsync(async x => { await x.GetRequiredService<IAgentRunService>().StopAsync(busy); return 0; });
        await OverAsync(other);

        var runs = await InAsync(x => x.GetRequiredService<IAgentRunService>().GetRunsAsync());
        var check = runs.Single(x => x.Steps == "5" && x.Key == "ABC-2");
        Assert.Equal((true, true, "app ABC-2 Bước 5", AgentRunStates.Done), (check.ByItself, check.Follow, check.Command, check.State));
        Assert.True((await RunAsync(code)).EndedAt <= check.StartedAt && check.EndedAt <= (await RunAsync(other)).StartedAt);
        // Its own end starts nothing more, and what nobody asked to go on stands still.
        Assert.Equal(4, runs.Count);
    }

    [Fact]
    public async Task Nothing_follows_a_run_that_changed_something_else()
    {
        Play(Logging("ABC-2", "ddrdp"), Writing("Bash", "app/Forms/B.cs"));
        await OverAsync(await FollowAsync("ABC-2", "4 approve"));
        await Task.Delay(300);
        Assert.Single(await InAsync(x => x.GetRequiredService<IAgentRunService>().GetRunsAsync()));
    }

    private Task<int?> TargetAsync(string key) => InAsync(async x => (await x.GetRequiredService<ApplicationDbContext>().AgentIssues.AsNoTracking().SingleOrDefaultAsync(y => y.IssueKey == key))?.TargetStep);

    private object Six(string key, string steps) => Writing("Write", $"TASK/issues/ABC/{key}/03-execution-log.md", "## Source Scope\n\n- Workflow: 6-step\n- Source scope: app\n\n| Step | Status |\n|---|---|\n" + string.Concat(steps.Select((x, n) => $"| {n + 1} - X | {(x == 'd' ? "Done" : x == 'r' ? "Ready for approval" : x == 'b' ? "Blocked" : "Pending")} |\n")));

    [Fact]
    public async Task A_batch_runs_step_by_step_waits_for_the_person_and_goes_on_from_there()
    {
        AgentTemplates.Create(Work, ["six", "roles"]);
        // Every run writes the same log here: Step 1 and 2 are over after the first, so Step 3 is next.
        Play(Six("ABC-9", "ddpppp"));
        await OverAsync(await FollowAsync("ABC-9", "1", "six", count: 5));
        await Task.Delay(500);
        await UntilIdleAsync();
        var runs = await InAsync(x => x.GetRequiredService<IAgentRunService>().GetRunsAsync());
        // Step 3 did not get done: the batch stops, is kept, and the person hears of it.
        Assert.Equal(["1", "3"], runs.Select(x => x.Steps).Reverse());
        Assert.Equal((true, true), (runs[0].Follow, runs[0].ByItself));
        Assert.Equal(5, await TargetAsync("ABC-9"));
        Assert.Contains(_notices.Posted, x => x.Kind == "run.paused");

        // Again, without saying how far: it goes on to where it was to go. The approval is the person's.
        Play(Six("ABC-9", "ddrppp"));
        await OverAsync(await FollowAsync("ABC-9", "3", count: 0));
        await UntilIdleAsync();
        Assert.Equal(5, await TargetAsync("ABC-9"));
        Assert.Equal(3, (await InAsync(x => x.GetRequiredService<IAgentRunService>().GetRunsAsync())).Count);

        // A single step ends the batch.
        Play(Six("ABC-9", "ddrppp"));
        await OverAsync(await FollowAsync("ABC-9", "3", count: 1));
        Assert.Null(await TargetAsync("ABC-9"));
    }

    private async Task UntilIdleAsync()
    {
        for (var n = 0; n < 100 && Worker.Snapshot().Any(x => !AgentRunStates.IsOver(x.State)); n++)
        {
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task The_six_steps_run_with_their_own_command_and_keep_the_issue()
    {
        Assert.Equal("AgentWork.Error.Run.NoPrompts(AgentWork.Flow.six)", (await Assert.ThrowsAsync<AiUserException>(() => FollowAsync("ABC-9", "1", "six"))).Message);
        AgentTemplates.Create(Work, ["six", "roles"]);
        Play();
        var first = await OverAsync(await FollowAsync("ABC-9", "1", "six", "Có đổi màn B không?", count: 1));
        Assert.Equal((@"Làm theo TASK\prompts-6-buoc: ABC-9, repo app, bước 1", "six"), (first.Command, first.Workflow));
        Assert.Equal(first.Command + "\n\nLời nhắn của người dùng:\nCó đổi màn B không?", first.Answer);
        Assert.Equal("ABC-9", (await InAsync(x => x.GetRequiredService<ApplicationDbContext>().AgentSessions.AsNoTracking().SingleAsync())).IssueKey);
        // Toolkit made the files before the AI began.
        Assert.Contains("- Source scope: app", File.ReadAllText(Path.Combine(Work, "TASK", "issues", "ABC", "ABC-9", "03-execution-log.md")));
        Assert.Empty(first.Report!.Changes);

        // An issue that began with another workflow is not carried over, and orders are not mixed up.
        Assert.Equal("AgentWork.Error.Run.Workflow(ABC-1)", (await Assert.ThrowsAsync<AiUserException>(() => FollowAsync("ABC-1", "1", "six"))).Message);
        Assert.Equal("AgentWork.Error.Run.Input", (await Assert.ThrowsAsync<AiUserException>(() => FollowAsync("ABC-9", "3 confirm", "six"))).Message);
    }

    [Fact]
    public async Task Only_the_dev_role_writes_the_approved_files()
    {
        AgentTemplates.Create(Work, ["six", "roles"]);
        Write("TASK/issues/ABC/ABC-9/02-analysis-and-plan.md", "## Scope Lock\n\n### Allowed Changes\n\n| Repository path | Symbol |\n|---|---|\n| `app\\Forms\\A.cs` | - |\n");
        Write("TASK/issues/ABC/ABC-9/03-execution-log.md", "## Source Scope\n\n- Workflow: 6-step\n- Source scope: app\n\n| Step | Status |\n|---|---|\n| 1 - A | Done |\n| 2 - B | Done |\n| 3 - C | Ready for approval |\n| 4 - D | Pending |\n");
        object As(string? role, string path) => new { tool = "Edit", role, input = new { file_path = Path.GetFullPath(Path.Combine(Work, path)) }, writes = Path.GetFullPath(Path.Combine(Work, path)), text = "x" };
        Play(As(null, "app/Forms/A.cs"), As("qa", "app/Forms/A.cs"), As("dev", "app/Forms/A.cs"), As("dev", "app/Forms/B.cs"), As(null, "TASK/issues/ABC/ABC-9/04-test-cases.md"));
        var code = await OverAsync(await StartAsync("ABC-9", "4 approve", "Nút chưa sáng"));
        Assert.Equal(@"Làm theo TASK\prompts-6-buoc: ABC-9, repo app, bước 4 approve" + "\n\nGóp ý của người dùng sau khi kiểm tra:\nNút chưa sáng\nEdit: deny\nEdit: deny\nEdit: \nEdit: deny\nEdit:", code.Answer);
        Assert.True(File.Exists(Path.Combine(code.Report!.Backup, "rules", "TASK", "prompts-6-buoc", "README.md")));
        Assert.True(File.Exists(Path.Combine(code.Report.Backup, "rules", "TASK", "vai-tro", "dev.md")));
    }

    [Fact]
    public async Task The_time_the_person_took_is_kept_with_the_run()
    {
        Play(new { tool = "AskUserQuestion", input = new { questions = new[] { new { question = "Repo nào?", header = "Repo", options = new[] { new { label = "app", description = "" } } } } } });
        var id = await StartAsync("ABC-1", "5");
        var asking = await UntilAsync(id, x => x.Request is not null);
        await Task.Delay(1300);
        await ReplyAsync(asking, true, "app");
        await OverAsync(id);
        var row = await InAsync(x => x.GetRequiredService<ApplicationDbContext>().AgentRuns.AsNoTracking().SingleAsync());
        Assert.InRange(row.WaitedSeconds, 1, 30);
        Assert.Equal(0.25, row.Cost);
    }

    private Task SettleAsync(int parallel, bool split) => InAsync(async x => await x.GetRequiredService<IAgentRunService>().SaveSettingsAsync(new AgentWorkSettingsRequest { Parallel = parallel, Split = split ? ["app"] : [] }));

    private Task<T> BranchesAsync<T>(Func<IAgentBranchService, Task<T>> work) => InAsync(x => work(x.GetRequiredService<IAgentBranchService>()));

    [Fact]
    public async Task Code_is_written_in_a_copy_of_its_own_and_comes_back_when_the_person_says_so()
    {
        await SettleAsync(2, split: true);
        var copy = Path.Combine(Work + ".wt", "ABC-2", "app");
        object Edit(string path) => new { tool = "Edit", input = new { file_path = path }, writes = path, text = "ai" };
        Play(Edit(Path.GetFullPath(Path.Combine(Work, "app/Forms/A.cs"))), Edit(Path.Combine(copy, "Forms", "A.cs")), Edit(Path.Combine(copy, "Forms", "B.cs")),
            new { tool = "Bash", input = new { command = "python x.py" }, writes = Path.Combine(copy, "Forms", "New.cs"), text = "new" },
            // The person goes on in their own copy meanwhile.
            new { tool = "Bash", input = new { command = "dir" }, writes = Path.Combine(Work, "app", "Forms", "B.cs"), text = "mine" });
        var run = await OverAsync(await StartAsync("ABC-2", "4 approve"));
        Assert.Equal((AgentRunStates.Done, "app ABC-2 Bước 4 approve\nEdit: deny\nEdit: \nEdit: deny\nBash: \nBash:"), (run.State, run.Answer));
        Assert.Equal(("1", "ai"), (File.ReadAllText(Path.Combine(Work, "app/Forms/A.cs")), File.ReadAllText(Path.Combine(copy, "Forms", "A.cs"))));
        Assert.Equal([("Forms/A.cs", "scope"), ("Forms/New.cs", "outside"), ("Forms/B.cs", "unsure")], run.Report!.Changes.Select(x => (x.Path, x.Place)));
        Assert.Equal("1", File.ReadAllText(Path.Combine(run.Report.Backup, "source", "app", "Forms", "A.cs")));

        // What the page shows as open is what stands in the copy.
        var shown = (await InAsync(x => x.GetRequiredService<IAgentWorkService>().GetChangesAsync("ABC-2"))).Single();
        Assert.Equal((true, "Forms/A.cs"), (shown.IsOwn, shown.Files.Single().File.Path));

        var tried = await BranchesAsync(x => x.ReturnAsync(new AgentWorkReturnRequest { Key = "ABC-2" }));
        Assert.Equal((false, null, "main"), (tried.Done, tried.Repos.Single().Problem, tried.Repos.Single().Into));
        Assert.Equal([("Forms/A.cs", true), ("Forms/New.cs", false)], tried.Repos.Single().Changes.Select(x => (x.Path, x.InScope)));
        Assert.Equal(["Forms/A.cs"], tried.Repos.Single().Picked);
        Assert.Equal("1", File.ReadAllText(Path.Combine(Work, "app/Forms/A.cs")));
        Assert.Equal("AgentWork.Error.Branch.NotCommitted(app)", (await Assert.ThrowsAsync<AiUserException>(() => BranchesAsync(async x => { await x.RemoveAsync(new AgentWorkRemoveRequest { Key = "ABC-2" }); return 0; }))).Message);

        Assert.True((await BranchesAsync(x => x.ReturnAsync(new AgentWorkReturnRequest { Key = "ABC-2", Apply = true }))).Done);
        Assert.Equal(("ai", "mine"), (File.ReadAllText(Path.Combine(Work, "app/Forms/A.cs")), File.ReadAllText(Path.Combine(Work, "app/Forms/B.cs"))));
        var waiting = (await BranchesAsync(x => x.GetAsync("ABC-2"))).Single();
        Assert.Equal(("main", false, 1), (waiting.ReturnedTo, waiting.IsNewer, waiting.NotCommitted.Count));
        foreach (var args in new[] { new[] { "commit", "-q", "-m", "ABC-2 fix", "--", "Forms/A.cs" } })
        {
            using var git = Process.Start(new ProcessStartInfo("git", ["-c", "user.name=x", "-c", "user.email=x@example.local", .. args]) { WorkingDirectory = Path.Combine(Work, "app") })!;
            await git.WaitForExitAsync();
        }

        Assert.Empty((await BranchesAsync(x => x.GetAsync("ABC-2"))).Single().NotCommitted);
        await BranchesAsync(async x => { await x.RemoveAsync(new AgentWorkRemoveRequest { Key = "ABC-2" }); return 0; });
        Assert.False(Directory.Exists(Work + ".wt"));
        Assert.Empty(await BranchesAsync(x => x.GetAsync("ABC-2")));
    }

    [Fact]
    public async Task Files_the_person_is_changing_are_not_copied_without_a_word()
    {
        await SettleAsync(2, split: true);
        Write("app/Forms/A.cs", "open");
        Assert.Equal(@"AgentWork.Error.Run.Dirty(app\Forms\A.cs)", (await Assert.ThrowsAsync<AiUserException>(() => StartAsync("ABC-2", "4 approve"))).Message);
    }

    [Fact]
    public async Task Two_issues_run_at_once_but_not_in_one_working_copy()
    {
        await SettleAsync(2, split: false);
        Issue("ABC-3", locked: true);
        Play(new { tool = "sleep" });
        var first = await StartAsync("ABC-2", "4 approve");
        await UntilAsync(first, x => x.Answer == "sleeping");
        // Both would write in the person's own copy of "app": the second waits, one that only reads does not.
        var second = await StartAsync("ABC-3", "4 approve");
        var third = await StartAsync("ABC-1", "3 confirm");
        await UntilAsync(third, x => x.Answer == "sleeping");
        Assert.Equal(AgentRunStates.Queued, (await RunAsync(second)).State);
        var fourth = await StartAsync("ABC-9", "1", null, "app");
        await Task.Delay(300);
        Assert.Equal(AgentRunStates.Queued, (await RunAsync(fourth)).State);
        Play();
        await InAsync(async x => { await x.GetRequiredService<IAgentRunService>().StopAsync(first); return 0; });
        Assert.Equal(AgentRunStates.Stopped, (await OverAsync(first)).State);
        Assert.Equal((AgentRunStates.Done, AgentRunStates.Running), ((await OverAsync(second)).State, (await RunAsync(third)).State));
        await InAsync(async x => { await x.GetRequiredService<IAgentRunService>().StopAsync(null); return 0; });
        await UntilIdleAsync();
    }

    [Fact]
    public async Task One_after_the_other_and_each_can_be_stopped()
    {
        Play(new { tool = "sleep" });
        var first = await StartAsync("ABC-1", "5");
        await UntilAsync(first, x => x.Answer == "sleeping");
        Play();
        var second = await StartAsync("ABC-2", "3 confirm");
        var third = await StartAsync("ABC-9", "1");
        Assert.Equal("AgentWork.Error.Run.Busy(ABC-1)", (await Assert.ThrowsAsync<AiUserException>(() => StartAsync("ABC-1", "5"))).Message);
        Assert.Equal(AgentRunStates.Queued, (await RunAsync(second)).State);

        await InAsync(async x => { await x.GetRequiredService<IAgentRunService>().StopAsync(third); return 0; });
        Assert.Equal(AgentRunStates.Stopped, (await RunAsync(third)).State);
        await InAsync(async x => { await x.GetRequiredService<IAgentRunService>().StopAsync(first); return 0; });
        Assert.Equal((AgentRunStates.Stopped, true), (await OverAsync(first)) is var stopped ? (stopped.State, stopped.Report is not null) : default);
        Assert.Equal(AgentStates.Stopped, await SessionStateAsync(first));
        Assert.Equal(AgentRunStates.Done, (await OverAsync(second)).State);
    }

    [Fact]
    public async Task A_usage_limit_holds_the_queue_until_the_person_goes_on()
    {
        Play(new { tool = "limit" });
        var first = await StartAsync("ABC-1", "5");
        var over = await OverAsync(first);
        Assert.Equal((AgentRunStates.Failed, "rate_limit"), (over.State, over.Reason));
        Play();
        var second = await StartAsync("ABC-2", "3 confirm");
        await Task.Delay(300);
        Assert.Equal(("rate_limit", AgentRunStates.Queued), (Worker.Paused, (await RunAsync(second)).State));
        Worker.Resume();
        Assert.Equal(AgentRunStates.Done, (await OverAsync(second)).State);
    }

    [Fact]
    public async Task Nobody_else_is_let_through_the_gate()
    {
        using var client = new HttpClient();
        async Task<HttpStatusCode> PostAsync(string path, string? token, string? origin = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Address + path) { Content = JsonContent.Create(new { tool_name = "Write" }) };
            if (token is not null)
            {
                request.Headers.Add(AgentRunProgram.TokenHeader, token);
            }

            if (origin is not null)
            {
                request.Headers.Add("Origin", origin);
            }

            return (await client.SendAsync(request)).StatusCode;
        }

        foreach (var path in new[] { AgentRunProgram.GuardPath, AgentRunProgram.SignalPath, AgentRunProgram.AskPath })
        {
            Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden), (await PostAsync(path, null), await PostAsync(path, new string('a', 64)), await PostAsync(path, null, "http://evil.example")));
        }

        // Anything but 200 stops the tool call in Claude Code, so an ended run can do nothing more.
        Assert.Contains("\"onFailure\":\"block\"", AgentRunProgram.Settings(Address, "x"));
    }

    [Theory]
    [InlineData("ABC-1", "4", "AgentWork.Error.Run.Input")]
    [InlineData("ABC-1", "5; rm", "AgentWork.Error.Run.Input")]
    [InlineData("ABC", "1", "AgentWork.Error.Run.Input")]
    [InlineData("ISSUE-001", "1", "AgentWork.Error.Run.Input")]
    [InlineData("ABC-77", "5", "AgentWork.Error.NotFound")]
    public async Task Only_the_steps_of_the_workflow_are_run(string key, string steps, string message)
    {
        Assert.Equal(message, (await Assert.ThrowsAsync<AiUserException>(() => StartAsync(key, steps))).Message);
        Assert.Equal("AgentWork.Error.Run.Repo(..)", (await Assert.ThrowsAsync<AiUserException>(() => StartAsync("ABC-1", "1", null, ".."))).Message);
    }

    [Fact]
    public async Task What_ran_when_Toolkit_closed_is_told_as_stopped()
    {
        await InAsync(async x =>
        {
            var db = x.GetRequiredService<ApplicationDbContext>();
            db.AgentRuns.Add(new AgentRun { UserId = "an", IssueKey = "ABC-1", Steps = "5", Command = "x", SessionId = "s", State = AgentRunStates.Running, QueuedAt = DateTime.UtcNow });
            foreach (var id in new[] { "s", "another program's" })
            {
                db.AgentSessions.Add(new AgentSession { UserId = "an", SessionId = id, State = AgentStates.Running, LastAt = DateTime.UtcNow });
            }

            return await db.SaveChangesAsync();
        });
        await Worker.StartAsync(CancellationToken.None);
        Assert.Equal((AgentRunStates.Stopped, "closed"), (await RunAsync(1)) is var run ? (run.State, run.Reason) : default);
        Assert.Equal([("another program's", AgentStates.Running), ("s", AgentStates.Stopped)], (await InAsync(x => x.GetRequiredService<ApplicationDbContext>().AgentSessions.AsNoTracking().ToListAsync())).Select(x => (x.SessionId, x.State)).Order());
    }

    private Task<string> SessionStateAsync(int run) => InAsync(async x =>
    {
        var db = x.GetRequiredService<ApplicationDbContext>();
        return await db.AgentSessions.Where(y => y.SessionId == db.AgentRuns.First(z => z.Id == run).SessionId).Select(y => y.State).SingleAsync();
    });

    private sealed class Programs : IAiCliPrograms
    {
        public Task<AiCliProgram?> FindAsync(string kind, CancellationToken cancellationToken) => Task.FromResult<AiCliProgram?>(new AiCliProgram(Path.Combine(AppContext.BaseDirectory, "FakeCli.exe"), new Version(2, 1, 358)));

        public Task<IReadOnlyList<AiCliStatus>> GetStatusAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Owner : IDeviceOwnerService
    {
        public string? OwnerId => "an";

        public Task<ApplicationUser> GetOrCreateOwnerAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Notices : IAgentNotifier
    {
        public System.Collections.Concurrent.ConcurrentBag<AgentNotice> Posted { get; } = [];

        public void Post(AgentNotice notice, int session, long signal) => Posted.Add(notice);

        public void Say(AgentNotice notice) => Posted.Add(notice);
    }
}
