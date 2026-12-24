using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Ai.Mcp;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>Toolkit's MCP server: who gets in, what each tool answers over the sample Jira, and that no tool writes.</summary>
public sealed class McpTests : IDisposable
{
    private const string Key = "HITUM-1";
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly User _user = new();
    private readonly TestTexts<ToolboxWeb.Web.SharedResource> _texts = new();
    private readonly AppModeInfo _mode = AppModeInfo.Create(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = @"C:\Dữ liệu\Toolkit" }).Build(), ".");
    private readonly AiConnectionService _connections;
    private readonly McpAccessService _access;
    private readonly McpCaller _caller = new() { ClientId = 1 };
    private readonly IJiraClient _client = Watched.Over(new FakeJiraClient("https://jira.test", "an"));
    private readonly McpJiraTools _tools;

    public McpTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        foreach (var id in new[] { "an", "binh" })
        {
            _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }

        var log = new NoOpActivityLogService();
        _connections = new AiConnectionService(_db, _user, new AiSecretProtector(new EphemeralDataProtectionProvider()), null!, new AiCliPrograms(_ => []), TestAccess.Desktop(), log, _texts);
        _access = new McpAccessService(_db, _user, _connections, new AiCliPrograms(_ => []), _mode, log, _texts);
        var catalogs = new JiraCatalogService(_db, _user, _mode, new HttpContextAccessor(), log, _texts, new JiraCatalogProgress());
        var work = new JiraWorkService(catalogs);
        var session = new JiraSession { BrowserSessionId = "desktop", BaseUrl = "https://jira.test", Username = "an", DisplayName = "An", Client = _client };
        var reader = new JiraReadTools(work, new JiraRequestService(work), catalogs, new JiraWorklogService(catalogs, log, _texts, NullLogger<JiraWorklogService>.Instance), _connections, _texts, NullLogger<JiraReadTools>.Instance);
        _tools = new McpJiraTools(new Jira(session), reader, _connections, _access, _caller, _texts);
        Catalogs = catalogs;
        Session = session;
    }

    private JiraCatalogService Catalogs { get; }
    private JiraSession Session { get; }
    private Watched Seen => (Watched)(object)_client;

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private Task OpenAsync(params string[] blocked) =>
        _connections.SaveRulesAsync(new AiRules { Enabled = true, BlockedProjects = [.. blocked], Mcp = new McpRules { Enabled = true } });

    private async Task<string> TokenAsync(string app = McpApps.Other)
    {
        var text = (await _access.AddClientAsync(new McpClientInput { App = app, Name = "Thử" }, "http://localhost:5180/mcp")).Text;
        return text[text.IndexOf("tkm_", StringComparison.Ordinal)..][..68];
    }

    private async Task<JsonObject> AskAsync(string tool, object? arguments = null)
    {
        var result = await _tools.CallAsync(tool, JsonSerializer.SerializeToNode(arguments ?? new { })!.AsObject(), default);
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!.AsObject();
    }

    private async Task<string> RefusedAsync(string tool, object? arguments = null)
    {
        var result = await _tools.CallAsync(tool, JsonSerializer.SerializeToNode(arguments ?? new { })!.AsObject(), default);
        Assert.True(result.IsError, result.Text);
        return result.Text;
    }

    private async Task<string> SomeKeyAsync() =>
        (string)(await AskAsync(McpTools.Search, new { jql = "assignee = currentUser()", limit = 1 }))["issues"]![0]!["key"]!;

    // ------------------------------------------------------------------ the protocol

    private Task<JsonObject?> SendAsync(string message) => McpProtocol.HandleAsync(JsonNode.Parse(message), _tools, default);

    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2026-07-28", "2025-11-25")]
    public async Task Connecting_agrees_on_a_version_this_server_knows(string asked, string agreed)
    {
        var answer = await SendAsync("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"ASKED"}}""".Replace("ASKED", asked));
        Assert.Equal((agreed, 0), ((string)answer!["result"]!["protocolVersion"]!, (int)answer["id"]!));
        Assert.NotNull(answer["result"]!["capabilities"]!["tools"]);
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", null)]
    [InlineData("""{"jsonrpc":"2.0","id":7,"result":{}}""", null)]
    [InlineData("""{"jsonrpc":"2.0","id":"a","method":"server/discover"}""", McpProtocol.MethodNotFound)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"jira_delete"}}""", McpProtocol.InvalidParams)]
    [InlineData("""{"jsonrpc":"2.0","id":null,"method":"ping"}""", McpProtocol.InvalidRequest)]
    [InlineData("""{"id":1,"method":"ping"}""", McpProtocol.InvalidRequest)]
    [InlineData("""[]""", McpProtocol.InvalidRequest)]
    public async Task Other_messages(string message, int? error) => Assert.Equal(error, (int?)(await SendAsync(message))?["error"]?["code"]);

    [Fact]
    public async Task Tools_say_that_they_only_read_and_a_turned_off_one_is_gone()
    {
        await OpenAsync();
        await _access.SetToolAsync(McpTools.Issue, false);
        var tools = (await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        Assert.Equal(McpTools.All.Select(x => x.Name).Where(x => x != McpTools.Issue), tools.Select(x => (string)x!["name"]!));
        Assert.All(tools, x => Assert.True((bool)x!["annotations"]!["readOnlyHint"]!));
        Assert.Equal("Ai.Mcp.ToolOff", await RefusedAsync(McpTools.Issue, new { key = Key }));
        Assert.DoesNotContain("GetWorkIssueAsync", Seen.Called);

        await _access.SetToolAsync(McpTools.Issue, true);
        Assert.Equal(McpTools.All.Count, (await _tools.ListAsync(default)).Count);
    }

    // ------------------------------------------------------------------ the tools

    [Fact]
    public async Task Every_tool_answers_and_none_writes()
    {
        await OpenAsync();
        await Catalogs.SyncAsync(Session, new JiraCatalogSyncRequest { Kinds = [.. McpTools.CatalogKinds] });
        Seen.Called.Clear();

        var key = await SomeKeyAsync();
        var issue = await AskAsync(McpTools.Issue, new { key });
        Assert.Equal((key, "me"), ((string)issue["issue"]!["key"]!, (string)issue["issue"]!["assignee"]!));
        Assert.Contains("Ai.Label.Description", (string)issue["text"]!);
        Assert.True((int)(await AskAsync(McpTools.MyWork))["openSubtasks"]!["count"]! > 0);
        Assert.NotEmpty((await AskAsync(McpTools.NextSteps, new { key }))["steps"]!.AsArray());
        Assert.NotNull((await AskAsync(McpTools.LoggedTime))["totalHours"]);
        foreach (var kind in McpTools.CatalogKinds)
        {
            Assert.NotEmpty((await AskAsync(McpTools.Catalog, new { kind }))["items"]!.AsArray());
        }

        // A new name here has to be looked at: does it only read?
        string[] reads = ["SearchWorkAsync", "GetWorkIssueAsync", "GetIssueDetailAsync", "GetTransitionsAsync", "SearchIssuesAsync", "GetMyNameAsync", "CountIssuesAsync"];
        Assert.Empty(Seen.Called.Except(reads));
    }

    [Fact]
    public async Task Late_work_is_found_and_marked_as_late()
    {
        await OpenAsync();
        var late = (await AskAsync(McpTools.Search, new { jql = "assignee = currentUser() AND statusCategory != Done AND due < startOfDay() ORDER BY due ASC", limit = 50 }))["issues"]!.AsArray();
        Assert.NotEmpty(late);
        Assert.All(late, x => Assert.True(x!["daysLate"] is not null || x["waiting"] is not null, x.ToJsonString()));
        Assert.Equal(late.Select(x => (string)x!["due"]!).Order(StringComparer.Ordinal), late.Select(x => (string)x!["due"]!));
    }

    [Fact]
    public async Task Jira_checks_the_names_in_a_query_that_was_written_by_a_model()
    {
        // Without this Jira 9.14 answers "nothing found" to a status that does not exist (JIRA_API.md).
        await OpenAsync();
        object? strict = null;
        Seen.Answer = (name, args) =>
        {
            strict = name == "SearchWorkAsync" ? args![3] : strict;
            return null;
        };
        await AskAsync(McpTools.Search, new { jql = "assignee = currentUser()" });
        Assert.Equal(true, strict);
        await AskAsync(McpTools.MyWork);
        Assert.Equal(false, strict);
    }

    [Fact]
    public async Task Lately_finished_work_comes_first_and_a_long_list_says_that_there_is_more()
    {
        await OpenAsync();
        var start = new DateTime(2026, 12, 1);
        var issues = Enumerable.Range(1, 60).Select(i => new JiraWorkIssue { Key = $"A-{i}", Summary = "Việc", StatusCategory = "done", Updated = start.AddHours(i), DueDate = start.AddDays(-i).ToString("yyyy-MM-dd") }).ToList();
        Seen.Answer = (name, args) => name == "SearchWorkAsync" ? Task.FromResult(new JiraWorkSearchResult { Issues = ((string)args![0]!).Contains("subTaskIssueTypes", StringComparison.Ordinal) ? issues : [], Total = 60 }) : null;
        var finished = (await AskAsync(McpTools.MyWork, new { finished_days = 30 }))["finishedSubtasks"]!;
        Assert.Equal((60, true, "A-60"), ((int)finished["count"]!, (bool)finished["more"]!, (string)finished["issues"]![0]!["key"]!));
    }

    [Fact]
    public void Lists_that_are_too_long_lose_their_ends_but_none_goes_missing()
    {
        static object List(string name, int count) => new { count, issues = Enumerable.Range(1, count).Select(i => new { key = $"{name}-{i}", title = new string('x', 100) }).ToList() };
        var answer = new { open = List("O", 10), finished = List("F", 50), waiting = List("W", 20) };
        var text = JiraReadTools.FinishList(answer, 6000);
        Assert.InRange(text.Length, 5700, 6000);
        var cut = JsonNode.Parse(text)!;
        Assert.Equal((10, 10, null), ((int)cut["open"]!["count"]!, cut["open"]!["issues"]!.AsArray().Count, cut["open"]!["more"]));
        Assert.Equal((50, true, "F-1"), ((int)cut["finished"]!["count"]!, (bool)cut["finished"]!["more"]!, (string)cut["finished"]!["issues"]![0]!["key"]!));
        Assert.Equal("W-1", (string)cut["waiting"]!["issues"]![0]!["key"]!);
        Assert.Equal(JiraReadTools.Finish(answer), JiraReadTools.FinishList(answer, 100000));
        // One long flat list, as a search gives it.
        var search = JsonNode.Parse(JiraReadTools.FinishList(new { more = false, issues = Enumerable.Range(1, 90).Select(i => new { key = $"A-{i}" }).ToList() }, 500))!;
        Assert.True((bool)search["more"]! && search["issues"]!.AsArray().Count is > 10 and < 90);
    }

    [Fact]
    public async Task Blocked_projects_are_not_read_and_not_listed()
    {
        await OpenAsync();
        var all = (await AskAsync(McpTools.Search, new { jql = "assignee = currentUser()", limit = 50 }))["issues"]!.AsArray().Select(x => (string)x!["key"]!).ToList();
        var key = all[0];
        var project = key.Split('-')[0];
        Assert.Contains(all, x => x.StartsWith(project + "-", StringComparison.Ordinal));

        await OpenAsync(project);
        Seen.Called.Clear();
        Assert.Equal($"Ai.ProjectBlocked({project})", await RefusedAsync(McpTools.Issue, new { key = key.ToLowerInvariant() }));
        Assert.Equal($"Ai.ProjectBlocked({project})", await RefusedAsync(McpTools.NextSteps, new { key }));
        Assert.Empty(Seen.Called);

        foreach (var answer in new[] { await AskAsync(McpTools.Search, new { jql = "assignee = currentUser()", limit = 50 }), await AskAsync(McpTools.MyWork, new { finished_days = 90 }), await AskAsync(McpTools.LoggedTime) })
        {
            Assert.DoesNotContain($"\"{project}-", answer.ToJsonString());
            Assert.Null(answer["total"]);
            Assert.Contains("Ai.Mcp.Note.Blocked", answer["notes"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task An_old_key_does_not_open_an_issue_moved_to_a_blocked_project()
    {
        await OpenAsync("MAT");
        Seen.Answer = (name, _) => name == "GetWorkIssueAsync" ? Task.FromResult<JiraWorkIssue?>(new JiraWorkIssue { Key = "MAT-5", Summary = "Bí mật" }) : null;
        Assert.Equal("Ai.ProjectBlocked(MAT)", await RefusedAsync(McpTools.Issue, new { key = "CU-5" }));
        Assert.DoesNotContain("GetIssueDetailAsync", Seen.Called);
    }

    [Fact]
    public async Task Secrets_are_masked_everywhere_and_people_are_not_named()
    {
        await OpenAsync();
        Seen.Answer = (name, _) => name switch
        {
            "GetWorkIssueAsync" => Task.FromResult<JiraWorkIssue?>(new JiraWorkIssue { Key = "A-1", Summary = "Đổi mật khẩu: Abc@123", Assignee = "Trần Bình", AssigneeName = "binh.tran", Reporter = "Lê Chi", CreatorName = "chi.le" }),
            "GetIssueDetailAsync" => Task.FromResult(new JiraIssueDetail { DescriptionHtml = "<p>Gọi 0912345678</p>", Comments = [new JiraIssueComment { Author = "Lê Chi", Created = new DateTime(2026, 12, 1), BodyHtml = "<p>gửi a@b.vn nhé \"đã\" xong</p>" }] }),
            _ => null
        };
        var result = await _tools.CallAsync(McpTools.Issue, new JsonObject { ["key"] = "A-1" }, default);
        foreach (var gone in new[] { "Abc@123", "0912345678", "a@b.vn", "binh.tran", "Bình", "chi.le", "Lê Chi" })
        {
            Assert.DoesNotContain(gone, result.Text);
        }

        var answer = JsonNode.Parse(result.Text)!;
        Assert.Equal("someone else", (string)answer["issue"]!["assignee"]!);
        Assert.Contains("Ai.Label.Role.reporter: gửi [EMAIL] nhé \"đã\" xong", (string)answer["text"]!);
    }

    [Fact]
    public async Task What_goes_wrong_is_told_without_what_was_asked()
    {
        await OpenAsync();
        Assert.StartsWith("Ai.Mcp.NeedJql", await RefusedAsync(McpTools.Search));
        Assert.StartsWith("Ai.Mcp.NeedKey", await RefusedAsync(McpTools.Issue, new { key = "A-1 OR 1=1" }));
        Assert.StartsWith("Ai.Mcp.NeedDate", await RefusedAsync(McpTools.LoggedTime, new { date = "24/12/2026" }));
        Assert.StartsWith("Ai.Mcp.NeedKind", await RefusedAsync(McpTools.Catalog, new { kind = "users" }));
        Assert.StartsWith("Ai.Mcp.NoCatalog", await RefusedAsync(McpTools.Catalog, new { kind = "projects" }));

        Seen.Answer = (name, _) => throw new JiraApiException(System.Net.HttpStatusCode.BadRequest, """{"errorMessages":["Field 'x' does not exist, ask a@b.vn"]}""");
        Assert.Equal("Ai.Mcp.BadQuery Field 'x' does not exist, ask [EMAIL]", await RefusedAsync(McpTools.Search, new { jql = "x = 1" }));
    }

    // ------------------------------------------------------------------ who gets in

    [Fact]
    public async Task A_token_is_told_once_kept_as_a_hash_and_ends_with_its_app()
    {
        var token = await TokenAsync();
        var row = await _db.AiMcpClients.AsNoTracking().SingleAsync();
        Assert.Equal(McpAccessService.HashOf(token), row.TokenHash);
        Assert.DoesNotContain(token, JsonSerializer.Serialize(await _access.GetStateAsync()));
        Assert.Equal(row.Id, (await _access.FindByTokenAsync(token))!.Id);
        Assert.Null(await _access.FindByTokenAsync(token[..^1] + "x"));
        Assert.Null(await _access.FindByTokenAsync(row.TokenHash));

        await _access.TouchAsync(row.Id, null);
        await _access.TouchAsync(row.Id, McpTools.Search);
        var seen = Assert.Single((await _access.GetStateAsync()).Clients);
        Assert.Equal((McpTools.Search, 1), (seen.LastTool, seen.Calls));

        // Not another person's to delete.
        _user.UserId = "binh";
        Assert.Empty((await _access.GetStateAsync()).Clients);
        await Assert.ThrowsAsync<AiUserException>(() => _access.DeleteClientAsync(row.Id));
        _user.UserId = "an";
        await _access.DeleteClientAsync(row.Id);
        Assert.Null(await _access.FindByTokenAsync(token));
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("no token", 401)]
    [InlineData("wrong token", 401)]
    [InlineData("web page", 403)]
    [InlineData("other name", 403)]
    [InlineData("mcp off", 403)]
    [InlineData("ai off", 403)]
    [InlineData("other owner", 401)]
    public async Task The_gate_lets_in_only_a_known_app_on_this_computer(string? wrong, int status)
    {
        await _connections.SaveRulesAsync(new AiRules { Enabled = wrong != "ai off", Mcp = new McpRules { Enabled = wrong != "mcp off" } });
        var token = await TokenAsync();
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new McpEndpointAttribute()), "mcp"));
        context.Request.Host = new HostString(wrong == "other name" ? "evil.example" : "127.0.0.1", 5180);
        if (wrong != "no token")
        {
            context.Request.Headers.Authorization = "Bearer " + (wrong == "wrong token" ? token.Replace("tkm_", "tkm_0") : token);
        }

        if (wrong == "web page")
        {
            context.Request.Headers.Origin = "http://localhost:5180";
        }

        var passed = false;
        var caller = new McpCaller();
        await new McpGateMiddleware(_ => { passed = true; return Task.CompletedTask; })
            .InvokeAsync(context, _access, _connections, new Owner(wrong == "other owner" ? "binh" : "an"), caller, _texts);
        Assert.Equal((status, status == 200, status == 200), (context.Response.StatusCode, passed, caller.ClientId > 0));
        Assert.Equal(status == 200 ? "an" : null, passed ? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value : null);
    }

    [Fact]
    public async Task Other_pages_do_not_pass_the_gate_as_an_app()
    {
        var context = new DefaultHttpContext();
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "page"));
        var caller = new McpCaller();
        var passed = false;
        await new McpGateMiddleware(_ => { passed = true; return Task.CompletedTask; }).InvokeAsync(context, _access, _connections, new Owner("an"), caller, _texts);
        Assert.Equal((true, 0, false), (passed, caller.ClientId, context.User.Identity?.IsAuthenticated ?? false));
    }

    [Fact]
    public void An_ended_license_stops_it() => Assert.False(typeof(ToolboxWeb.Web.Controllers.McpController).IsDefined(typeof(AllowWhenUnlicensedAttribute), inherit: true));

    [Fact]
    public async Task Saving_the_rules_form_leaves_mcp_as_it_is()
    {
        await OpenAsync();
        await _access.SetToolAsync(McpTools.Search, false);
        await _connections.ChangeRulesAsync(new AiRules { DailyLimit = 5 });
        var rules = await _connections.GetRulesAsync();
        Assert.Equal((5, true, McpTools.Search), (rules.DailyLimit, rules.Mcp.Enabled, Assert.Single(rules.Mcp.ToolsOff)));
    }

    // ------------------------------------------------------------------ the configuration

    [Fact]
    public void Each_app_gets_a_configuration_it_can_read()
    {
        var command = new McpCommand(@"C:\Dữ liệu\it's\Toolkit.exe", ["--mcp", @"C:\Dữ liệu\Toolkit"]);
        string Write(string app) => McpSetup.Write(app, command, "tkm_1", "http://localhost:5180/mcp", @"C:\bin\claude.exe");

        var claude = JsonNode.Parse(Write(McpApps.ClaudeDesktop))!["mcpServers"]!["toolkit"]!;
        Assert.Equal((command.Program, "--mcp", command.Arguments[1], "tkm_1"), ((string)claude["command"]!, (string)claude["args"]![0]!, (string)claude["args"]![1]!, (string)claude["env"]!["TOOLKIT_MCP_TOKEN"]!));
        Assert.Equal("""
            [mcp_servers.toolkit]
            command = "C:\\Dữ liệu\\it's\\Toolkit.exe"
            args = ["--mcp", "C:\\Dữ liệu\\Toolkit"]
            env = { TOOLKIT_MCP_TOKEN = "tkm_1" }
            """, Write(McpApps.Codex));
        Assert.Equal(@"& 'C:\bin\claude.exe' mcp add toolkit --scope user --env TOOLKIT_MCP_TOKEN=tkm_1 -- 'C:\Dữ liệu\it''s\Toolkit.exe' --mcp 'C:\Dữ liệu\Toolkit'", Write(McpApps.ClaudeCode));
        Assert.Contains("http://localhost:5180/mcp", Write(McpApps.Other));
    }

    // ------------------------------------------------------------------ helpers

    private sealed class User : ICurrentUserService
    {
        public string UserId { get; set; } = "an";
        public string? UserName => UserId;
        public string? DisplayName => UserId;
        public bool IsAuthenticated => true;
        public string AuthSource => AuthSources.Local;
        public bool IsJiraUser => false;
        public string? JiraBaseUrl => null;
        public string? JiraUsername => null;
    }

    private sealed class Owner(string id) : IDeviceOwnerService
    {
        public string? OwnerId => id;
        public Task<ApplicationUser> GetOrCreateOwnerAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Jira(JiraSession session) : IDesktopJiraService
    {
        public bool IsConfigured => true;
        public DesktopJiraStatus GetStatus() => throw new NotSupportedException();
        public Task<JiraSession?> GetSessionAsync(CancellationToken cancellationToken = default) => Task.FromResult<JiraSession?>(session);
        public Task<DesktopJiraResult> TestAsync(DesktopJiraInput input, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DesktopJiraResult> SaveAsync(DesktopJiraInput input, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveAsync() => throw new NotSupportedException();
        public Task DropSessionAsync() => throw new NotSupportedException();
    }

    /// <summary>The sample Jira, with a list of the methods that were called and a way to answer some of them.</summary>
    public class Watched : DispatchProxy
    {
        private IJiraClient _inner = null!;

        public List<string> Called { get; } = [];

        /// <summary>Null passes the call on.</summary>
        public Func<string, object?[]?, object?>? Answer { get; set; }

        public static IJiraClient Over(IJiraClient inner)
        {
            var proxy = Create<IJiraClient, Watched>();
            ((Watched)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (!method!.IsSpecialName)
            {
                lock (Called)
                {
                    Called.Add(method.Name);
                }

                if (Answer?.Invoke(method.Name, args) is { } answer)
                {
                    return answer;
                }
            }

            return method.Invoke(_inner, args);
        }
    }
}
