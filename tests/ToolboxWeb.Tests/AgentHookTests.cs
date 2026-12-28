using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Tests;

/// <summary>Connecting Claude Code: only Toolkit's own entries come and go in the person's settings.</summary>
public sealed class AgentHookSetupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-hook-").FullName;
    private readonly IConfiguration _configuration;

    public AgentHookSetupTests() => _configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = Path.Combine(_root, "data"), ["Desktop:ClaudeFolder"] = Path.Combine(_root, "claude")
    }).Build();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Settings => Path.Combine(_root, "claude", "settings.json");

    private string Sender => Path.Combine(_root, "data", "agent-hook.curl");

    private AgentHookSetup Setup(string address = "http://127.0.0.1:5180")
    {
        var setup = new AgentHookSetup(AppModeInfo.Create(_configuration, _root), _configuration, NullLogger<AgentHookSetup>.Instance);
        setup.ListenAt(address);
        return setup;
    }

    private void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        File.WriteAllText(Settings, text);
    }

    [Theory]
    // As Claude Code writes it, with a hook of the person on an event of ours and one on another.
    [InlineData("{\n  \"model\": \"opus\",\n  \"hooks\": {\n    \"SessionStart\": [\n      {\n        \"hooks\": [\n          {\n            \"type\": \"command\",\n            \"command\": \"python -c \\\"print('é <b>')\\\"\"\n          }\n        ]\n      }\n    ],\n    \"Stop\": [\n      {\n        \"hooks\": [\n          {\n            \"type\": \"command\",\n            \"command\": \"beep\"\n          }\n        ]\n      }\n    ]\n  },\n  \"n\": 1.50\n}\n")]
    [InlineData("{\r\n    \"env\": {\r\n        \"A\": \"1\"\r\n    }\r\n}")]
    [InlineData("{}\n")]
    public void Connecting_and_taking_away_gives_the_same_file_back(string text)
    {
        Write(text);
        var setup = Setup();
        Assert.Equal("off", setup.Read().State);
        Assert.True(setup.Change(connect: true, setup.Read().Version));
        Assert.Equal("on", setup.Read().State);
        var now = JsonNode.Parse(File.ReadAllText(Settings))!;
        Assert.All(AgentHookSetup.Events, x => Assert.Contains("agent-hook.curl", now["hooks"]![x.Event]!.ToJsonString()));
        Assert.Equal(text.Contains("\r\n"), File.ReadAllText(Settings).Contains("\r\n"));

        // Twice adds nothing.
        Assert.True(setup.Change(connect: true, setup.Read().Version));
        Assert.True(JsonNode.DeepEquals(now, JsonNode.Parse(File.ReadAllText(Settings))));

        Assert.True(setup.Change(connect: false, setup.Read().Version));
        Assert.Equal(text, File.ReadAllText(Settings));
        Assert.False(File.Exists(Sender));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(_root, "data", "agent-backup", "claude")).Length);
    }

    [Fact]
    public void A_person_without_settings_gets_a_file_with_the_entries_only()
    {
        var setup = Setup();
        Assert.True(setup.Change(connect: true, setup.Read().Version));
        Assert.Equal(["hooks"], JsonNode.Parse(File.ReadAllText(Settings))!.AsObject().Select(x => x.Key));
        var stop = JsonNode.Parse(File.ReadAllText(Settings))!["hooks"]!["Stop"]![0]!["hooks"]![0]!;
        // In the background, so the agent never waits for Toolkit.
        Assert.Equal((true, "command", "-q"), ((bool)stop["async"]!, (string)stop["type"]!, (string)stop["args"]![0]!));
    }

    [Theory]
    [InlineData("{ // a remark\n \"model\": \"opus\" }")]
    [InlineData("[1]")]
    [InlineData("{ \"hooks\": [] }")]
    [InlineData("{ \"hooks\": { \"Stop\": {} } }")]
    [InlineData("half a file {")]
    public void Settings_of_another_form_are_not_touched(string text)
    {
        Write(text);
        var setup = Setup();
        Assert.False(setup.Change(connect: true, setup.Read().Version));
        Assert.Equal(text, File.ReadAllText(Settings));
        Assert.False(Directory.Exists(Path.Combine(_root, "data", "agent-backup")));
    }

    [Fact]
    public void Settings_that_changed_since_they_were_shown_are_not_touched()
    {
        Write("{}");
        var setup = Setup();
        var shown = setup.Read().Version;
        Write("{\"model\":\"opus\"}");
        Assert.False(setup.Change(connect: true, shown));
        Assert.Equal("{\"model\":\"opus\"}", File.ReadAllText(Settings));
    }

    [Fact]
    public void What_a_removed_copy_left_behind_goes_and_another_copy_stays()
    {
        string Entry(string path) => $$"""{ "hooks": [{ "type": "command", "command": "curl.exe", "args": ["-K", {{JsonSerializer.Serialize(path)}}] }] }""";
        var other = Path.Combine(_root, "other", "agent-hook.curl");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "x");
        Write($$"""{ "hooks": { "Stop": [{{Entry(Path.Combine(_root, "gone", "agent-hook.curl"))}}, {{Entry(other)}}] } }""");
        var setup = Setup();
        Assert.Equal("old", setup.Read().State);
        Assert.True(setup.Change(connect: true, setup.Read().Version));
        Assert.Equal("on", setup.Read().State);
        Assert.True(setup.Change(connect: false, setup.Read().Version));
        Assert.Equal(other, (string)Assert.Single(JsonNode.Parse(File.ReadAllText(Settings))!["hooks"]!["Stop"]!.AsArray())!["hooks"]![0]!["args"]![1]!);
    }

    [Fact]
    public void Another_start_keeps_the_token_and_tells_the_new_port()
    {
        var setup = Setup();
        Assert.False(setup.IsMine(null));
        setup.Change(connect: true, setup.Read().Version);
        var token = File.ReadAllLines(Sender).Single(x => x.Contains(AgentHookSetup.TokenHeader)).Split(": ")[1].TrimEnd('"');
        Assert.True(setup.IsMine(token));

        var later = Setup("http://127.0.0.1:61000/");
        Assert.True(later.IsMine(token));
        Assert.False(later.IsMine(token[..^1] + "x"));
        Assert.Contains("url = \"http://127.0.0.1:61000/api/agent-hook\"", File.ReadAllText(Sender));
        Assert.Equal("on", later.Read().State);

        // Without the sender file the entries send nothing: the screen offers to connect again.
        File.Delete(Sender);
        Assert.Equal("old", Setup().Read().State);
    }
}

/// <summary>From a report to what the screen shows, on the real migrations.</summary>
public sealed class AgentSessionServiceTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-session-").FullName;
    private readonly AgentLive _live = new();
    private readonly Notices _notices = new();

    public AgentSessionServiceTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
        foreach (var key in new[] { "ABC-1", "ABC-2" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(_root, "TASK", "issues", "ABC", key)).FullName;
            File.WriteAllText(Path.Combine(folder, DossierReader.LogFile), "| Step | Status |\n|---|---|\n| 1 - A | Done |\n| 2 - B | Done |\n| 3 - C | Done |\n");
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private AiConnectionService Rules => new(_db, new TestAccess.JiraPerson(), new AiSecretProtector(new EphemeralDataProtectionProvider()), null!, new AiCliPrograms(_ => []), TestAccess.Desktop(), new NoOpActivityLogService(), new TestTexts<ToolboxWeb.Web.SharedResource>());

    private AgentSessionService Service => new(_db, new TestAccess.JiraPerson(), Rules, new AgentWorkspace(), _live, _notices);

    private async Task SendAsync(string happened, object? more = null, string session = "s1", string? cwd = null)
    {
        var body = new Dictionary<string, object?> { ["session_id"] = session, ["cwd"] = cwd ?? _root, ["hook_event_name"] = happened };
        foreach (var property in more?.GetType().GetProperties() ?? [])
        {
            body[property.Name] = property.GetValue(more);
        }

        await Service.ReceiveAsync(JsonSerializer.SerializeToElement(body));
        _db.ChangeTracker.Clear();
    }

    private Task ToolAsync(string happened, string tool, object input, string id, string session = "s1") => SendAsync(happened, new { tool_name = tool, tool_input = input, tool_use_id = id, duration_ms = 5 }, session);

    private async Task StartAsync() => await Rules.SaveRulesAsync(new AiRules { AgentWorkspace = _root });

    [Fact]
    public async Task A_command_ties_the_session_to_its_issue_until_the_next_one()
    {
        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "edu ABC-1 Bước 1,2,3" });
        await ToolAsync("PreToolUse", "Bash", new { command = "build" }, "t1");
        var running = Assert.Single((await Service.GetLiveAsync(null)).Sessions!);
        Assert.Equal(("ABC-1", "command", "1,2,3", AgentStates.Running, "run", "build", null), (running.Key, running.LinkedBy, running.Steps, running.State, running.Last!.Kind, running.Last.Text, running.Last.Ok));

        await ToolAsync("PostToolUse", "Bash", new { command = "build" }, "t1");
        // Another issue's file does not take the session away from the command.
        await ToolAsync("PostToolUse", "Write", new { file_path = Path.Combine(_root, "TASK", "issues", "ABC", "ABC-2", "x.md") }, "t2");
        await SendAsync("UserPromptSubmit", new { prompt = "làm tiếp" });
        await SendAsync("Stop", new { background_tasks = Array.Empty<object>() });
        Assert.Equal([("prompt", null), ("run", true), ("edit", true), ("prompt", null), ("stop", (bool?)null)], (await Service.GetTimelineAsync("ABC-1")).Select(x => (x.Kind, x.Ok)));

        await SendAsync("UserPromptSubmit", new { prompt = "ABC-2 Bước 3 confirm" });
        var now = Assert.Single((await Service.GetLiveAsync(null)).Sessions!);
        Assert.Equal(("ABC-2", "3 confirm"), (now.Key, now.Steps));
        Assert.Equal((5, 1), ((await Service.GetTimelineAsync("ABC-1")).Count, (await Service.GetTimelineAsync("ABC-2")).Count));
        Assert.Empty(await Service.GetTimelineAsync(null));
    }

    [Fact]
    public async Task Without_a_command_the_folder_it_writes_into_tells_the_issue()
    {
        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "phân tích giúp tôi" });
        await ToolAsync("PostToolUse", "Read", new { file_path = Path.Combine(_root, "edu", "a.cs") }, "t1");
        Assert.Null(Assert.Single((await Service.GetLiveAsync(null)).Sessions!).Key);
        await ToolAsync("PostToolUse", "Edit", new { file_path = Path.Combine(_root, "TASK", "issues", "ABC", "ABC-2", "02-analysis-and-plan.md") }, "t2");
        Assert.Equal(("ABC-2", "folder"), (Assert.Single((await Service.GetLiveAsync(null)).Sessions!) is var x ? (x.Key, x.LinkedBy) : default));
        // What came before belongs to it too.
        Assert.Equal(["prompt", "read", "edit"], (await Service.GetTimelineAsync("ABC-2")).Select(y => y.Kind));
    }

    [Fact]
    public async Task The_end_of_a_tool_may_come_before_its_start()
    {
        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-1 Bước 5" });
        await ToolAsync("PostToolUseFailure", "Bash", new { command = "test" }, "t1");
        await ToolAsync("PreToolUse", "Bash", new { command = "test" }, "t1");
        Assert.Equal(("run", false, 5), (Assert.Single(await Service.GetTimelineAsync("ABC-1"), x => x.Kind == "run") is var x ? (x.Kind, x.Ok, x.DurationMs) : default));
    }

    [Fact]
    public async Task Other_projects_leave_nothing_behind_but_show_that_the_connection_works()
    {
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-1 Bước 1" });
        Assert.Null((await Service.GetLiveAsync(null)).LastSignalAt);

        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-1 Bước 1" }, cwd: Path.GetTempPath());
        await SendAsync("SessionEnd", cwd: _root, session: "s2");
        var live = await Service.GetLiveAsync(null);
        Assert.Empty(live.Sessions!);
        Assert.NotNull(live.LastSignalAt);
        Assert.Equal((0, 0), (_db.AgentSessions.Count(), _db.AgentEvents.Count()));
        // Nothing new: the page gets no sessions.
        Assert.Null((await Service.GetLiveAsync(live.Version)).Sessions);
    }

    [Fact]
    public async Task A_question_is_shown_while_it_waits_and_never_stored()
    {
        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-1 Bước 1" });
        await ToolAsync("PreToolUse", "AskUserQuestion", new { questions = new[] { new { question = "Mẫu riêng cho trường nào?" } } }, "q1");
        var asking = Assert.Single((await Service.GetLiveAsync(null)).Sessions!);
        Assert.Equal((AgentStates.Asking, "Mẫu riêng cho trường nào?"), (asking.State, asking.Said));
        Assert.DoesNotContain(_db.AgentEvents.AsNoTracking(), x => x.Text.Contains("Mẫu riêng"));
        Assert.Equal([("asking", "ABC-1")], _notices.Posted.Select(x => (x.Kind, x.Key)));

        await ToolAsync("PostToolUse", "AskUserQuestion", new { questions = Array.Empty<object>() }, "q1");
        Assert.Equal((AgentStates.Running, null), (Assert.Single((await Service.GetLiveAsync(null)).Sessions!) is var x ? (x.State, x.Said) : default));
    }

    [Fact]
    public async Task Messages_can_be_turned_off_and_old_sessions_go()
    {
        await StartAsync();
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-1 Bước 1" }, "old");
        await SendAsync("StopFailure", new { error = "rate_limit" }, "old");
        Assert.Equal(["failed"], _notices.Posted.Select(x => x.Kind));
        var rules = await Rules.GetRulesAsync();
        rules.AgentNotify = false;
        await Rules.SaveRulesAsync(rules);
        await SendAsync("StopFailure", new { error = "rate_limit" }, "old");
        Assert.Single(_notices.Posted);

        await _db.AgentSessions.ExecuteUpdateAsync(x => x.SetProperty(y => y.LastAt, DateTime.UtcNow.AddDays(-31)));
        _live.CleanedAt = default;
        await SendAsync("UserPromptSubmit", new { prompt = "ABC-2 Bước 1" }, "new");
        Assert.Equal(["new"], _db.AgentSessions.Select(x => x.SessionId));
        Assert.Single(_db.AgentEvents);
    }

    [Theory]
    [InlineData(AgentStates.Idle, 30, null)]
    [InlineData(AgentStates.Idle, 90, "done")]
    [InlineData(AgentStates.Failed, 1, "failed")]
    [InlineData(AgentStates.Permission, 1, "permission")]
    [InlineData(AgentStates.Background, 90, null)]
    [InlineData(AgentStates.Stopped, 90, null)]
    public void Only_what_the_person_waits_for_is_said(string state, int seconds, string? kind)
    {
        var now = DateTime.UtcNow;
        Assert.Equal(kind, AgentSessionService.NoticeOf(new AgentSession { State = state, IssueKey = "ABC-1", TurnAt = now.AddSeconds(-seconds) }, AgentStates.Running, now)?.Kind);
    }

    [Theory]
    [InlineData("127.0.0.1", null, true, 200)]
    [InlineData("localhost", null, true, 200)]
    [InlineData("127.0.0.1", null, false, 401)]
    [InlineData("127.0.0.1", "http://evil.example", true, 403)]
    [InlineData("evil.example", null, true, 403)]
    public async Task Only_this_computer_with_the_token_is_heard(string host, string? origin, bool withToken, int status)
    {
        await StartAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = Path.Combine(_root, "data"), ["Desktop:ClaudeFolder"] = Path.Combine(_root, "claude") }).Build();
        var setup = new AgentHookSetup(AppModeInfo.Create(configuration, _root), configuration, NullLogger<AgentHookSetup>.Instance);
        setup.ListenAt("http://127.0.0.1:5180");
        setup.Change(connect: true, setup.Read().Version);
        var token = File.ReadAllLines(Path.Combine(_root, "data", "agent-hook.curl")).Single(x => x.Contains(AgentHookSetup.TokenHeader)).Split(": ")[1].TrimEnd('"');

        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Loopback } };
        (context.Request.Method, context.Request.Path, context.Request.Host) = ("POST", AgentHookSetup.Path, new HostString(host, 5180));
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { session_id = "s", cwd = _root, hook_event_name = "UserPromptSubmit", prompt = "ABC-1 Bước 1" })));
        if (withToken)
        {
            context.Request.Headers[AgentHookSetup.TokenHeader] = token;
        }

        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        await new AgentHookGateMiddleware(_ => throw new InvalidOperationException("passed on"), NullLogger<AgentHookGateMiddleware>.Instance).InvokeAsync(context, setup, new Owner(), Service, _live);
        Assert.Equal((status, status == 200 ? 1 : 0), (context.Response.StatusCode, _db.AgentSessions.Count()));
    }

    private sealed class Owner : IDeviceOwnerService
    {
        public string? OwnerId => "an";

        public Task<ApplicationUser> GetOrCreateOwnerAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Notices : IAgentNotifier
    {
        public List<AgentNotice> Posted { get; } = [];

        public void Post(AgentNotice notice, int session, long signal) => Posted.Add(notice);

        public void Say(AgentNotice notice) => Posted.Add(notice);
    }
}
