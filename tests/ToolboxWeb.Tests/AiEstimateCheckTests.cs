using System.Text.RegularExpressions;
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
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>The estimate check from end to end over made-up Jira issues and a made-up AI.</summary>
public sealed partial class AiEstimateCheckTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 11, 1);

    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Jira _jira = new();
    private readonly Service _service = new();
    private readonly JiraSession _session = new() { BrowserSessionId = "t", BaseUrl = "https://jira.test", Username = "an", DisplayName = "An", Client = null! };
    private readonly AiConnectionService _connections;
    private readonly AiTaskService _tasks;
    private readonly AiJiraService _ai;

    public AiEstimateCheckTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
        var user = new User();
        var texts = new Texts();
        _connections = new AiConnectionService(_db, user, new AiSecretProtector(new EphemeralDataProtectionProvider()), _service, new AiCliPrograms(_ => []), TestAccess.Desktop(), new NoOpActivityLogService(), texts);
        _tasks = new AiTaskService(_db, user, _connections, _service, new AiPreviewStore(TimeProvider.System), new AiRunGate(), texts, NullLogger<AiTaskService>.Instance);
        _ai = new AiJiraService(_db, user, _jira, null!, _tasks, _connections, texts);
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    // Subtask i is made on day i and finished the day after: 4 hours estimated, 6 logged.
    private async Task ReadyAsync(int count, params string[] blocked)
    {
        await _connections.SaveRulesAsync(new AiRules { Enabled = true, BlockedProjects = [.. blocked] });
        await _connections.SaveAsync(new AiConnectionInput { Name = "Claude", Kind = AiConnectionKinds.Anthropic, Model = "m", Secret = "made-up-key" });
        for (var i = 1; i <= count; i++)
        {
            _jira.Issues.Add(new JiraWorkIssue
            {
                Key = $"NTTM-{i}", Summary = $"Việc {i}", Project = "NTTM", Subtask = true, Parent = "NTTM-900", StatusCategory = "done",
                EstimateSeconds = 4 * 3600, EstimateHours = 4, SpentSeconds = 6 * 3600, LoggedHours = 6, Created = Start.AddDays(i), Updated = Start.AddDays(i + 1)
            });
        }

        _jira.Issues.Add(new JiraWorkIssue { Key = "NTTM-900", Summary = "Issue cha", Project = "NTTM", IssueType = "Bug" });
        _jira.Details["NTTM-900"] = new JiraIssueDetail
        {
            DescriptionHtml = "<p>Mô tả</p>",
            Comments = [new JiraIssueComment { Author = "x", Created = Start.AddDays(5), BodyHtml = "<p>Bình luận ngày năm</p>" }]
        };
    }

    private async Task<List<int>> SendAsync(IEnumerable<AiTrialItem> items)
    {
        var ids = new List<int>();
        foreach (var item in items)
        {
            ids.Add((await _tasks.RunAsync(item.Preview.Id, item.Preview.ConnectionId)).RunId);
        }

        return ids;
    }

    [Fact]
    public async Task Tells_only_what_was_known_when_the_subtask_was_made()
    {
        await ReadyAsync(25);
        var items = await _ai.PrepareTrialAsync(_session);
        Assert.Equal(AiJiraRules.TrialSize, items.Count);
        Assert.Empty(_service.Sent);
        foreach (var item in items)
        {
            var number = int.Parse(item.Key[5..]);
            var similar = SimilarKey().Matches(item.Preview.Content).Select(x => int.Parse(x.Groups[1].Value)).ToList();
            // Finished before it was made: never itself, never a later one.
            Assert.All(similar, x => Assert.True(x < number, $"{item.Key} was told about NTTM-{x}"));
            Assert.Equal(number >= 5, item.Preview.Content.Contains("Bình luận ngày năm"));
            Assert.Equal((4m, 6m), (item.EstimateHours, item.LoggedHours));
        }
    }

    [Fact]
    public async Task Passing_opens_the_suggestions_for_several_and_is_kept()
    {
        await ReadyAsync(20);
        _service.Hours = 5;
        var trial = await _ai.FinishTrialAsync(_session, await SendAsync(await _ai.PrepareTrialAsync(_session)));
        Assert.Equal((20, 2m, 1m, 0, true, "m"), (trial.Count, trial.MineError, trial.AiError, trial.Same, trial.Passed, trial.Model));
        var state = await _connections.GetStateAsync();
        Assert.True(state.Ready.Bulk);
        Assert.Equal(20, state.Rules.EstimateTrial?.Count);
        Assert.All(await _db.AiRuns.ToListAsync(), x => Assert.Equal((AiFeatures.EstimateTrial, (decimal?)5m), (x.Feature, x.SuggestedHours)));
    }

    [Fact]
    public async Task Doing_worse_keeps_them_closed()
    {
        await ReadyAsync(20);
        _service.Hours = 12;
        Assert.False((await _ai.FinishTrialAsync(_session, await SendAsync(await _ai.PrepareTrialAsync(_session)))).Passed);
        Assert.False((await _connections.GetReadyAsync()).Bulk);
    }

    [Fact]
    public async Task Needs_enough_finished_work_and_real_runs()
    {
        await ReadyAsync(9);
        Assert.Equal("Ai.Check20.TooFew", (await Assert.ThrowsAsync<AiUserException>(() => _ai.PrepareTrialAsync(_session))).Message);
        Assert.Equal("Ai.Check20.NoResult", (await Assert.ThrowsAsync<AiUserException>(() => _ai.FinishTrialAsync(_session, [1, 2, 3]))).Message);
    }

    [Fact]
    public async Task Blocked_work_is_neither_asked_about_nor_named_as_similar()
    {
        await ReadyAsync(12, "ABC");
        _jira.Issues.Insert(0, new JiraWorkIssue { Key = "ABC-1", Summary = "Việc bí mật", Project = "ABC", Subtask = true, Parent = "ABC-9", SpentSeconds = 3600, LoggedHours = 1, EstimateSeconds = 3600, EstimateHours = 1, Created = Start, Updated = Start });
        Assert.All(await _ai.PrepareTrialAsync(_session), x => Assert.DoesNotContain("bí mật", x.Preview.Content + x.Summary));
        var preview = await _ai.PrepareEstimateAsync(_session, "NTTM-900", "Việc bí mật");
        Assert.DoesNotContain("ABC-1", preview.Content);

        // A blocked project is refused before Jira is read.
        _jira.Reads = 0;
        Assert.Equal("Ai.ProjectBlocked", (await Assert.ThrowsAsync<AiUserException>(() => _ai.PrepareSummaryAsync(_session, "ABC-1"))).Message);
        Assert.Equal(0, _jira.Reads);
    }

    [Fact]
    public async Task Source_goes_with_an_estimate_when_asked_but_never_with_the_check()
    {
        await ReadyAsync(12);
        var folder = Directory.CreateTempSubdirectory("toolkit-estimate-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "LopHoc.cs"), "class LopHoc { string password = \"Abc@12345\"; }");
            Assert.DoesNotContain("LopHoc.cs", (await _ai.PrepareEstimateAsync(_session, "NTTM-900", "Sửa lớp học")).Content);
            await _connections.ChangeRulesAsync(new AiRules { SourceEnabled = true, SourceFolder = folder });

            var preview = await _ai.PrepareEstimateAsync(_session, "NTTM-900", "Sửa lớp học");
            Assert.Contains("class LopHoc", preview.Content);
            Assert.DoesNotContain("Abc@12345", preview.Content);
            Assert.DoesNotContain(folder, preview.Content);
            Assert.Contains("Ai.Estimate.SourceInstructions", preview.Instructions);
            Assert.Contains(preview.Notes, x => x.StartsWith("Ai.Note.Source"));
            Assert.All(await _ai.PrepareTrialAsync(_session), x => Assert.DoesNotContain("LopHoc.cs", x.Preview.Content));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        // The folder is gone: the estimate still works and says so.
        Assert.Contains("Ai.Note.SourceMissing", (await _ai.PrepareEstimateAsync(_session, "NTTM-900", "Sửa lớp học")).Notes);
    }

    [GeneratedRegex(@"\(NTTM-(\d+),")]
    private static partial Regex SimilarKey();

    private sealed class Jira : IJiraWorkService
    {
        public List<JiraWorkIssue> Issues { get; } = [];
        public Dictionary<string, JiraIssueDetail> Details { get; } = [];
        public int Reads { get; set; }

        public Task<JiraWorkSearchResult> SearchAsync(JiraSession session, string jql, IReadOnlyList<string>? extraFields = null, CancellationToken cancellationToken = default) =>
            SearchFirstAsync(session, jql, 1000, extraFields, strict: false, cancellationToken);

        public Task<JiraWorkSearchResult> SearchFirstAsync(JiraSession session, string jql, int maxIssues, IReadOnlyList<string>? extraFields = null, bool strict = false, CancellationToken cancellationToken = default)
        {
            Reads++;
            var keys = jql.StartsWith("key in (", StringComparison.Ordinal) ? jql[8..^1].Split(", ") : null;
            var found = Issues.Where(x => keys is null ? x.Subtask && x.SpentSeconds > 0 : keys.Contains(x.Key)).OrderByDescending(x => x.Updated).Take(maxIssues).ToList();
            return Task.FromResult(new JiraWorkSearchResult { Issues = found, Total = found.Count });
        }

        public Task<JiraWorkIssue?> GetRowAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Issues.FirstOrDefault(x => x.Key == issueKey));
        }

        public Task<JiraIssueDetail> GetIssueAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Details.GetValueOrDefault(issueKey) ?? new JiraIssueDetail());
        }

        public Task<List<int?>> CountAsync(JiraSession session, IReadOnlyList<string> jqls, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<List<JiraParentState>> GetParentsAsync(JiraSession session, IReadOnlyList<string> keys, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Service : IAiConnector, IAiConnectorFactory
    {
        public decimal Hours { get; set; } = 5;
        public List<AiPrompt> Sent { get; } = [];

        public IAiConnector Get(string kind) => this;

        public Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
        {
            Sent.Add(prompt);
            return Task.FromResult(new AiReply($$"""{"hours":{{Hours}},"low":1,"high":20,"confidence":"medium","reasons":[],"similar":[]}""", "m-20261201", 10, 5));
        }

        public Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AiModelInfo>>([]);
    }

    private sealed class Texts : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);
        // Rows of similar work keep their arguments; messages are compared by key.
        public LocalizedString this[string name, params object[] arguments] => new(name, name.StartsWith("Ai.Label", StringComparison.Ordinal) ? $"{name}({string.Join(',', arguments)})" : name);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private sealed class User : ICurrentUserService
    {
        public string UserId => "an";
        public string? UserName => "an";
        public string? DisplayName => "An";
        public bool IsAuthenticated => true;
        public string AuthSource => AuthSources.Local;
        public bool IsJiraUser => false;
        public string? JiraBaseUrl => null;
        public string? JiraUsername => null;
    }
}
