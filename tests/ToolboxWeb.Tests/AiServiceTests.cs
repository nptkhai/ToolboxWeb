using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Tests;

/// <summary>Connections, rules and requests on a real SQLite database (in memory), with a connector that only records.</summary>
public sealed class AiServiceTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Recorder _service = new();
    private readonly Clock _clock = new();
    private readonly AiPreviewStore _previews;
    private readonly AiRunGate _gate = new();
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    public AiServiceTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        // The real migrations, so AddAi itself is tested too.
        _db.Database.Migrate();
        // As SQL: Program.cs, not a migration, adds some columns of this table.
        foreach (var id in new[] { "an", "binh" })
        {
            _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }

        _previews = new AiPreviewStore(_clock);
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private AiConnectionService Connections(string user = "an") =>
        new(_db, new User(user), new AiSecretProtector(_protection), _service, new AiCliPrograms(_ => []), TestAccess.Desktop(), new NoOpActivityLogService(), new Keys());

    private AiTaskService Tasks(string user = "an") =>
        new(_db, new User(user), Connections(user), _service, _previews, _gate, new Keys(), NullLogger<AiTaskService>.Instance);

    private static AiConnectionInput Claude(string name = "Claude") =>
        new() { Name = name, Kind = AiConnectionKinds.Anthropic, Model = "claude-opus-5-6", Effort = "medium", Secret = "made-up-key" };

    private async Task<int> ReadyAsync(string user = "an", Action<AiRules>? rules = null)
    {
        var value = new AiRules { Enabled = true };
        rules?.Invoke(value);
        await Connections(user).SaveRulesAsync(value);
        return await Connections(user).SaveAsync(Claude());
    }

    private static AiDraft Draft(string content = "Xin chào", string? issue = null) => new(AiFeatures.Trial, "Trả lời ngắn.", content, issue);

    private static async Task<string> RefusedAsync(Func<Task> work) => (await Assert.ThrowsAsync<AiUserException>(work)).Message;

    [Fact]
    public async Task Off_until_turned_on()
    {
        await Connections().SaveAsync(Claude());
        Assert.False((await Connections().GetRulesAsync()).Enabled);
        Assert.Equal("Ai.Disabled", await RefusedAsync(() => Tasks().PrepareAsync(Draft())));
        Assert.Empty(_service.Sent);
    }

    [Fact]
    public async Task Key_is_encrypted_and_never_shown()
    {
        await ReadyAsync();
        var row = await _db.AiConnections.AsNoTracking().SingleAsync();
        Assert.DoesNotContain("made-up-key", row.ProtectedSecret);
        var state = System.Text.Json.JsonSerializer.Serialize(await Connections().GetStateAsync());
        Assert.DoesNotContain("made-up-key", state);
        Assert.DoesNotContain(row.ProtectedSecret!, state);
        Assert.DoesNotContain("made-up-key", Connections().TargetOf(row).ToString());

        // The same row under another user's name cannot be read.
        row.UserId = "binh";
        Assert.Equal("Ai.SecretUnreadable", Assert.Throws<AiUserException>(() => Connections("binh").TargetOf(row)).Message);
    }

    [Fact]
    public async Task Sends_exactly_the_masked_preview()
    {
        var id = await ReadyAsync();
        var preview = await Tasks().PrepareAsync(Draft("Password: Abc@123, hỏi a@b.vn"));
        Assert.Empty(_service.Sent);
        var run = await Tasks().RunAsync(preview.Id, id);

        Assert.True(run.Ok);
        var (target, prompt) = Assert.Single(_service.Sent);
        Assert.Equal(preview.Content, prompt.Content);
        Assert.Equal(preview.Instructions, prompt.System);
        Assert.DoesNotContain("Abc@123", prompt.Content);
        Assert.Equal("made-up-key", target.Secret);

        var saved = await _db.AiRuns.AsNoTracking().SingleAsync();
        Assert.Equal((AiTaskService.OutcomeOk, 100L, 20L), (saved.Outcome, saved.InputTokens, saved.OutputTokens));
        Assert.Equal(0.0008m, run.CostUsd);
    }

    [Fact]
    public async Task Preview_expires_and_belongs_to_one_person()
    {
        var id = await ReadyAsync();
        var other = await ReadyAsync("binh");
        var preview = await Tasks().PrepareAsync(Draft());
        Assert.Equal("Ai.PreviewExpired", await RefusedAsync(() => Tasks("binh").RunAsync(preview.Id, other)));
        Assert.Equal("Ai.NoConnection", await RefusedAsync(() => Tasks().RunAsync(preview.Id, other)));
        Assert.Equal("Ai.PreviewExpired", await RefusedAsync(() => Tasks().RunAsync("nope", id)));
        _clock.Now += AiPreviewStore.Lifetime;
        Assert.Equal("Ai.PreviewExpired", await RefusedAsync(() => Tasks().RunAsync(preview.Id, id)));
        Assert.Empty(_service.Sent);
    }

    [Fact]
    public async Task Blocked_project_never_reaches_the_service()
    {
        var id = await ReadyAsync(rules: x => x.BlockedProjects = [" nttm "]);
        Assert.Equal("Ai.ProjectBlocked", await RefusedAsync(() => Tasks().PrepareAsync(Draft(issue: "NTTM-12"))));

        // Blocked after the preview was shown: still not sent.
        var preview = await Tasks().PrepareAsync(Draft(issue: "ABC-1"));
        await Connections().SaveRulesAsync(new AiRules { Enabled = true, BlockedProjects = ["ABC"] });
        Assert.Equal("Ai.ProjectBlocked", await RefusedAsync(() => Tasks().RunAsync(preview.Id, id)));
        Assert.Empty(_service.Sent);
    }

    [Fact]
    public async Task Failure_offers_the_next_connection_and_never_switches()
    {
        var first = await ReadyAsync();
        var second = await Connections().SaveAsync(Claude("Dự phòng"));
        _service.Fail = AiErrorKind.RateLimited;
        var preview = await Tasks().PrepareAsync(Draft());
        var run = await Tasks().RunAsync(preview.Id, first);
        Assert.False(run.Ok);
        Assert.Equal("Ai.Error.RateLimited", run.Message);
        Assert.Equal(second, run.Next?.Id);
        Assert.Single(_service.Sent);

        // The same preview can go to the next one when the person says so.
        _service.Fail = null;
        Assert.True((await Tasks().RunAsync(preview.Id, second)).Ok);
        Assert.Equal(["RateLimited", "ok"], await _db.AiRuns.OrderBy(x => x.Id).Select(x => x.Outcome).ToListAsync());
    }

    [Fact]
    public async Task Limits_hold_and_a_cancelled_request_counts()
    {
        var id = await ReadyAsync(rules: x => { x.DailyLimit = 2; x.MaxParallel = 1; });
        var preview = await Tasks().PrepareAsync(Draft());

        Assert.True(_gate.TryEnter("an", 1));
        Assert.Equal("Ai.Busy", await RefusedAsync(() => Tasks().RunAsync(preview.Id, id)));
        _gate.Leave("an");

        using var cancelled = new CancellationTokenSource();
        _service.OnRun = cancelled.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Tasks().RunAsync(preview.Id, id, cancelled.Token));
        _service.OnRun = null;
        Assert.Equal(AiTaskService.OutcomeCancelled, (await _db.AiRuns.SingleAsync()).Outcome);
        Assert.Equal(0, _gate.Running("an"));

        Assert.True((await Tasks().RunAsync(preview.Id, id)).Ok);
        Assert.Equal("Ai.DailyLimit", await RefusedAsync(() => Tasks().RunAsync(preview.Id, id)));
    }

    [Fact]
    public async Task Saved_key_does_not_follow_to_another_address()
    {
        var input = new AiConnectionInput { Name = "Nội bộ", Kind = AiConnectionKinds.OpenAi, BaseUrl = "https://ai.example.com/v1", Model = "m", Secret = "made-up-key" };
        input.Id = await Connections().SaveAsync(input);
        input.Secret = null;
        await Connections().TryAsync(input);
        Assert.Equal("made-up-key", _service.Asked[^1].Secret);

        input.BaseUrl = "https://other.example.com/v1";
        await Connections().TryAsync(input);
        Assert.Null(_service.Asked[^1].Secret);
        input.BaseUrl = null;
        Assert.Equal("Ai.Validation.Secret", await RefusedAsync(() => Connections().TryAsync(input)));
    }

    [Fact]
    public async Task People_do_not_see_or_change_each_others_connections()
    {
        var id = await ReadyAsync();
        Assert.Empty((await Connections("binh").GetStateAsync()).Connections);
        Assert.Equal("Ai.NotFound", await RefusedAsync(() => Connections("binh").DeleteAsync(id)));
        Assert.Equal("Ai.NotFound", await RefusedAsync(() => Connections("binh").CheckAsync(id)));
        var input = Claude();
        input.Id = id;
        Assert.Equal("Ai.NotFound", await RefusedAsync(() => Connections("binh").SaveAsync(input)));
        await Connections("binh").ReorderAsync([id]);
        Assert.Single((await Connections().GetStateAsync()).Connections);
    }

    [Fact]
    public async Task Order_and_check_are_kept()
    {
        var a = await ReadyAsync();
        var b = await Connections().SaveAsync(Claude("B"));
        await Connections().ReorderAsync([b, a, 999]);
        Assert.Equal([b, a], (await Connections().GetStateAsync()).Connections.Select(x => x.Id));

        Assert.True((await Connections().CheckAsync(a)).Ok);
        _service.Fail = AiErrorKind.Unauthorized;
        Assert.False((await Connections().CheckAsync(b)).Ok);
        var state = await Connections().GetStateAsync();
        Assert.Equal(["Unauthorized", "ok"], state.Connections.Select(x => x.CheckResult));
        Assert.Equal("Ai.Error.Unauthorized", state.Connections[0].CheckMessage);
    }

    [Fact]
    public async Task An_agent_CLI_needs_no_key_costs_nothing_per_token_and_says_what_it_adds()
    {
        var input = new AiConnectionInput { Name = "Codex", Kind = AiConnectionKinds.CodexCli, BaseUrl = "https://x.example.com", Model = "--oss", Secret = "made-up-key" };
        Assert.Equal("Ai.Validation.Model", await RefusedAsync(() => Connections().SaveAsync(input)));
        input.Model = "claude-opus-5-6";
        var id = await Connections().SaveAsync(input);
        var row = await _db.AiConnections.AsNoTracking().SingleAsync();
        Assert.Null(row.ProtectedSecret);
        Assert.Null(row.BaseUrl);

        await Connections().SaveRulesAsync(new AiRules { Enabled = true });
        var preview = await Tasks().PrepareAsync(Draft());
        Assert.Equal("Ai.Adds.codex-cli", preview.Adds);
        Assert.Null((await Tasks().RunAsync(preview.Id, id)).CostUsd);
        var usage = Assert.Single((await Connections().GetStateAsync()).Usage);
        Assert.True(usage.OnPlan);
        Assert.Null(usage.CostUsd);

        // An API connection offered after it adds nothing of its own.
        await Connections().SaveAsync(Claude());
        _service.Fail = AiErrorKind.CliSignedOut;
        var failed = await Tasks().RunAsync(preview.Id, id);
        Assert.Equal(("Ai.Error.CliSignedOut", "Claude", null), (failed.Message, failed.Next!.Name, failed.Next.Adds));
    }

    [Fact]
    public async Task Source_folder_must_exist_and_the_switch_and_check_are_kept()
    {
        var trial = new AiEstimateTrial(DateTime.UtcNow, 1, "m", 20, 2, 1, 0, true);
        await Connections().SaveRulesAsync(new AiRules { Enabled = true, EstimateTrial = trial });
        Task Change(bool on, string? folder) => Connections().ChangeRulesAsync(new AiRules { SourceEnabled = on, SourceFolder = folder });
        Assert.Equal("Ai.Validation.SourceNone", await RefusedAsync(() => Change(true, " ")));
        foreach (var folder in new[] { "src", @"C:\nowhere\at-all", Path.GetPathRoot(Path.GetTempPath())! })
        {
            Assert.Equal("Ai.Validation.SourceFolder", await RefusedAsync(() => Change(true, folder)));
        }

        await Change(true, Path.GetTempPath());
        var rules = await Connections().GetRulesAsync();
        Assert.Equal((true, true, Path.GetTempPath(), trial), (rules.Enabled, rules.SourceEnabled, rules.SourceFolder, rules.EstimateTrial));
    }

    private sealed class Recorder : IAiConnector, IAiConnectorFactory
    {
        public List<(AiTarget Target, AiPrompt Prompt)> Sent { get; } = [];
        public List<AiTarget> Asked { get; } = [];
        public AiErrorKind? Fail { get; set; }
        public Action? OnRun { get; set; }
        public string Text { get; set; } = "Chào bạn";

        public IAiConnector Get(string kind) => this;

        public Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
        {
            Sent.Add((target, prompt));
            OnRun?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Fail is { } kind ? throw new AiException(kind) : Task.FromResult(new AiReply(Text, target.Model, 100, 20));
        }

        public Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
        {
            Asked.Add(target);
            return Fail is { } kind ? throw new AiException(kind) : Task.FromResult<IReadOnlyList<AiModelInfo>>([new("claude-opus-5-6", "Opus"), new("models/m", "m")]);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Keys : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, name);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Fact]
    public async Task A_feature_uses_its_own_connection_while_that_is_on()
    {
        var first = await ReadyAsync();
        var second = await Connections().SaveAsync(Claude("Riêng"));
        await Connections().SaveRulesAsync(new AiRules { Enabled = true, FeatureConnections = new() { [AiFeatures.Summary] = second, ["other"] = 5 } });
        Assert.Equal([AiFeatures.Summary], (await Connections().GetRulesAsync()).FeatureConnections.Keys);
        var draft = new AiDraft(AiFeatures.Summary, "x", "y", Schema: AiAnswers.SummarySchema);
        Assert.Equal(second, (await Tasks().PrepareAsync(draft)).ConnectionId);
        Assert.Equal(first, (await Tasks().PrepareAsync(Draft())).ConnectionId);
        await Connections().SetConnectionEnabledAsync(second, false);
        Assert.Equal(first, (await Tasks().PrepareAsync(draft)).ConnectionId);
    }

    [Fact]
    public async Task Suggestions_for_several_open_only_for_the_model_that_passed()
    {
        var id = await ReadyAsync();
        async Task<bool> BulkAsync(AiEstimateTrial trial)
        {
            await Connections().SaveRulesAsync(new AiRules { Enabled = true, EstimateTrial = trial });
            return (await Connections().GetReadyAsync()).Bulk;
        }

        var passed = new AiEstimateTrial(DateTime.UtcNow, id, "claude-opus-5-6", 20, 2, 1, 0, true);
        Assert.False((await Connections().GetReadyAsync()).Bulk);
        Assert.True(await BulkAsync(passed));
        Assert.False(await BulkAsync(passed with { Passed = false }));
        Assert.False(await BulkAsync(passed with { Model = "claude-haiku-5-5" }));
        Assert.False(await BulkAsync(passed with { ConnectionId = id + 1 }));
    }

    [Fact]
    public async Task An_unusable_answer_is_a_failure_that_still_counts_its_tokens()
    {
        var id = await ReadyAsync();
        var preview = await Tasks().PrepareAsync(new AiDraft(AiFeatures.Estimate, "x", "y", "NTTM-1", AiAnswers.EstimateSchema));
        var run = await Tasks().RunAsync(preview.Id, id);
        Assert.Equal((false, "Ai.Error.BadReply"), (run.Ok, run.Message));
        _service.Text = """{"hours":4,"low":3,"high":6,"confidence":"high","reasons":[],"similar":[]}""";
        run = await Tasks().RunAsync(preview.Id, id);
        Assert.Equal(4, Assert.IsType<AiEstimateAnswer>(run.Answer).Hours);
        Assert.Null(run.Text);

        var saved = await _db.AiRuns.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal([("BadReply", 100L, null), ("ok", 100L, (decimal?)4)], saved.Select(x => (x.Outcome, x.InputTokens, x.SuggestedHours)));
        Assert.Equal(saved[1].Id, run.RunId);
    }

    private sealed class User(string id) : ICurrentUserService
    {
        public string UserId => id;
        public string? UserName => id;
        public string? DisplayName => id;
        public bool IsAuthenticated => true;
        public string AuthSource => AuthSources.Local;
        public bool IsJiraUser => false;
        public string? JiraBaseUrl => null;
        public string? JiraUsername => null;
    }
}
