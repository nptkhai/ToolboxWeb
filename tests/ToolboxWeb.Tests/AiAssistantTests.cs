using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>The Jira assistant from question to answer, with a made-up AI that follows a script and a made-up Jira.</summary>
public sealed class AiAssistantTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly User _user = new();
    private readonly Script _ai = new();
    private readonly Reader _jira = new();
    private readonly Clock _clock = new();
    private readonly AiConnectionService _connections;
    private readonly AiAssistantService _assistant;
    private readonly JiraSession _session = new() { BrowserSessionId = "t", BaseUrl = "https://jira.test", Username = "an", DisplayName = "An", Client = null! };

    public AiAssistantTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        foreach (var id in new[] { "an", "binh" })
        {
            _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }

        var texts = new TestTexts<ToolboxWeb.Web.SharedResource>();
        _connections = new AiConnectionService(_db, _user, new AiSecretProtector(new EphemeralDataProtectionProvider()), _ai, new AiCliPrograms(_ => []), TestAccess.Desktop(), new NoOpActivityLogService(), texts);
        var tasks = new AiTaskService(_db, _user, _connections, _ai, new AiPreviewStore(TimeProvider.System), new AiRunGate(), texts, NullLogger<AiTaskService>.Instance);
        _assistant = new AiAssistantService(tasks, _connections, _jira, new AiAssistantStore(_clock), _user, texts);
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private async Task ReadyAsync(params string[] blocked)
    {
        await _connections.SaveRulesAsync(new AiRules { Enabled = true, BlockedProjects = [.. blocked] });
        if ((await _connections.GetEnabledAsync()).Count == 0)
        {
            await _connections.SaveAsync(new AiConnectionInput { Name = "Claude", Kind = AiConnectionKinds.Anthropic, Model = "m", Secret = "made-up-key" });
        }
    }

    private Task<AiAssistantStep> SendAsync(AiAssistantStep step) =>
        _assistant.SendAsync(_session, new AiAssistantSendRequest { ConversationId = step.ConversationId, PreviewId = step.Next!.Id, ConnectionId = step.Next.ConnectionId });

    private static string Read(string tool, string jql = "", string key = "", int limit = 0) =>
        $$"""{"tool":"{{tool}}","jql":"{{jql}}","key":"{{key}}","kind":"","contains":"","date":"","limit":{{limit}},"finished_days":0}""";

    private static string Reads(params string[] reads) => $$"""{"reads":[{{string.Join(',', reads)}}],"answer":""}""";

    private static string Answer(string text) => new JsonObject { ["reads"] = new JsonArray(), ["answer"] = text }.ToJsonString();

    private static async Task<string> RefusedAsync(Func<Task> work) => (await Assert.ThrowsAsync<AiUserException>(work)).Message;

    [Fact]
    public async Task What_was_read_is_shown_before_it_is_sent_and_sent_as_shown()
    {
        await ReadyAsync();
        _ai.Replies = [Reads(Read(McpTools.Search, jql: "assignee = currentUser()", limit: 3)), Answer("Làm ab-1 trước, rồi ZZ-9.")];
        _jira.Results[McpTools.Search] = """{"issues":[{"key":"AB-1"}]}""";

        var first = await _assistant.AskAsync(null, "Việc nào gấp?");
        Assert.Equal(AiAssistantStep.Preview, first.Kind);
        Assert.Contains("Việc nào gấp?", first.Next!.Content);
        Assert.Empty(_ai.Sent);

        var second = await SendAsync(first);
        Assert.Equal((AiAssistantStep.Preview, 1), (second.Kind, _ai.Sent.Count));
        Assert.Equal("""{"jql":"assignee = currentUser()","limit":3}""", Assert.Single(_jira.Asked).Arguments);
        var read = Assert.Single(second.Reads!);
        Assert.Contains(read.Result, second.Next!.Content);

        var last = await SendAsync(second);
        Assert.Equal(second.Next.Content, _ai.Sent[1].Content);
        Assert.Equal((AiAssistantStep.Answer, "Làm AB-1 trước, rồi ZZ-9."), (last.Kind, last.Text));
        Assert.Equal(["AB-1"], last.Keys!);
        Assert.Equal(["ZZ-9"], last.UnknownKeys!);
        Assert.All(await _db.AiRuns.ToListAsync(), x => Assert.Equal((AiFeatures.Assistant, "ok"), (x.Feature, x.Outcome)));
    }

    [Fact]
    public async Task Only_the_step_that_was_just_shown_can_be_sent_and_only_by_its_owner()
    {
        await ReadyAsync();
        _ai.Replies = [Reads(Read(McpTools.MyWork)), Answer("Xong")];
        var first = await _assistant.AskAsync(null, "Hỏi");
        var second = await SendAsync(first);
        Assert.Equal("Ai.PreviewExpired()", await RefusedAsync(() => SendAsync(first)));

        _user.UserId = "binh";
        Assert.Equal("Ai.Assistant.Ended()", await RefusedAsync(() => SendAsync(second)));
        _user.UserId = "an";
        var last = await SendAsync(second);
        Assert.Equal(AiAssistantStep.Answer, last.Kind);
        Assert.Equal("Ai.PreviewExpired()", await RefusedAsync(() => SendAsync(second)));
    }

    [Fact]
    public async Task The_next_question_knows_the_last_answer_but_not_what_was_read_for_it()
    {
        await ReadyAsync();
        _ai.Replies = [Reads(Read(McpTools.MyWork)), Answer("Có 2 việc"), Answer("Vẫn 2")];
        _jira.Results[McpTools.MyWork] = "kết quả rất dài";
        var done = await SendAsync(await SendAsync(await _assistant.AskAsync(null, "Bao nhiêu việc?")));
        var next = await _assistant.AskAsync(done.ConversationId, "Còn giờ?");
        Assert.Contains("Bao nhiêu việc?", next.Next!.Content);
        Assert.Contains("Có 2 việc", next.Next.Content);
        Assert.DoesNotContain("kết quả rất dài", next.Next.Content);

        _clock.Now += AiAssistantStore.Lifetime + TimeSpan.FromMinutes(1);
        Assert.Equal("Ai.Assistant.Ended()", await RefusedAsync(() => _assistant.AskAsync(done.ConversationId, "Nữa?")));
    }

    [Fact]
    public async Task It_stops_reading_after_the_allowed_steps_and_never_reads_the_same_twice()
    {
        await ReadyAsync();
        _ai.Replies = [.. Enumerable.Repeat(Reads(Read(McpTools.Issue, key: "AB-1"), Read(McpTools.Issue, key: "AB-1")), 20)];
        var step = await _assistant.AskAsync(null, "Hỏi");
        for (var i = 1; i < AiAssistantService.MaxCalls; i++)
        {
            step = await SendAsync(step);
            Assert.Equal((AiAssistantStep.Preview, AiAssistantService.MaxCalls - i), (step.Kind, step.CallsLeft));
        }

        Assert.Contains("Ai.Assistant.Label.Last", step.Next!.Content);
        step = await SendAsync(step);
        Assert.Equal((AiAssistantStep.Answer, "Ai.Assistant.NoAnswer", AiAssistantService.MaxCalls), (step.Kind, step.Text, _ai.Sent.Count));
        Assert.Single(_jira.Asked);
    }

    [Fact]
    public async Task A_project_blocked_meanwhile_ends_the_conversation()
    {
        await ReadyAsync();
        _ai.Replies = [Reads(Read(McpTools.MyWork)), Answer("x")];
        var second = await SendAsync(await _assistant.AskAsync(null, "Hỏi"));
        await ReadyAsync("AB");
        Assert.Equal("Ai.Assistant.RulesChanged()", await RefusedAsync(() => SendAsync(second)));
        Assert.Equal("Ai.Assistant.Ended()", await RefusedAsync(() => SendAsync(second)));
        Assert.Single(_ai.Sent);
    }

    [Fact]
    public async Task A_failed_step_can_be_sent_again()
    {
        await ReadyAsync();
        _ai.Replies = ["", Answer("Được rồi")];
        var first = await _assistant.AskAsync(null, "Hỏi");
        var failed = await SendAsync(first);
        Assert.Equal((AiAssistantStep.Failed, "Ai.Error.BadReply"), (failed.Kind, failed.Run!.Message));
        Assert.Equal("Được rồi", (await SendAsync(first)).Text);
    }

    [Fact]
    public async Task Secrets_in_the_question_are_masked_and_a_long_reading_is_cut()
    {
        await ReadyAsync();
        _ai.Replies = [Reads(Read(McpTools.Search, jql: "text ~ x"), Read(McpTools.MyWork), Read(McpTools.LoggedTime)), Answer("x")];
        foreach (var tool in new[] { McpTools.Search, McpTools.MyWork, McpTools.LoggedTime })
        {
            _jira.Results[tool] = string.Concat(Enumerable.Repeat("chữ ", 20000));
        }

        var first = await _assistant.AskAsync(null, "Mật khẩu: Abc@123 là của ai?");
        Assert.DoesNotContain("Abc@123", first.Next!.Content + first.Question);
        var second = await SendAsync(first);
        Assert.Equal(3, second.Reads!.Count);
        Assert.InRange(second.Next!.Content.Length, 30000, AiTaskService.MaxContentLength);
    }

    [Fact]
    public async Task Off_means_nothing_is_asked()
    {
        await _connections.SaveRulesAsync(new AiRules());
        Assert.Equal("Ai.Disabled()", await RefusedAsync(() => _assistant.AskAsync(null, "Hỏi")));
        await ReadyAsync();
        Assert.StartsWith("Ai.Assistant.QuestionLength", await RefusedAsync(() => _assistant.AskAsync(null, "  ")));
        Assert.Equal("Ai.Assistant.Ended()", await RefusedAsync(() => _assistant.AskAsync("nowhere", "Hỏi")));
    }

    [Fact]
    public async Task Seeing_each_step_first_is_the_default_and_the_rules_form_does_not_change_it()
    {
        await ReadyAsync();
        Assert.False((await _connections.GetRulesAsync()).AssistantAuto);
        await _assistant.SetAutoAsync(true);
        await _connections.ChangeRulesAsync(new AiRules { DailyLimit = 7 });
        var rules = await _connections.GetRulesAsync();
        Assert.Equal((true, 7), (rules.AssistantAuto, rules.DailyLimit));
    }

    [Theory]
    [InlineData("""{"reads":[],"answer":" "}""")]
    [InlineData("""{"answer":"x"}""")]
    [InlineData("""{"reads":[{"tool":"jira_delete"}],"answer":""}""")]
    public void An_answer_without_a_use_is_refused(string text) =>
        Assert.Equal(AiErrorKind.BadReply, Assert.Throws<AiException>(() => AiAnswers.Read(AiFeatures.Assistant, text, new Dictionary<string, string>())).Kind);

    private sealed class Script : IAiConnector, IAiConnectorFactory
    {
        public List<string> Replies { get; set; } = [];
        public List<AiPrompt> Sent { get; } = [];
        public IAiConnector Get(string kind) => this;

        public Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
        {
            Sent.Add(prompt);
            var text = Replies[0];
            Replies.RemoveAt(0);
            return Task.FromResult(new AiReply(text, target.Model, 1, 1));
        }

        public Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AiModelInfo>>([]);
    }

    private sealed class Reader : IJiraReadTools
    {
        public Dictionary<string, string> Results { get; } = [];
        public List<(string Tool, string Arguments)> Asked { get; } = [];

        public Task<McpToolResult> RunAsync(JiraSession session, string name, JsonObject arguments, CancellationToken cancellationToken)
        {
            Asked.Add((name, arguments.ToJsonString()));
            return Task.FromResult(new McpToolResult(Results.GetValueOrDefault(name, "{}")));
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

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
}
