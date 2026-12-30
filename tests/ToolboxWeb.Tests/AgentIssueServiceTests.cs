using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>The issues of the AI work screen, on the sample Jira, and what is remembered for each.</summary>
public sealed class AgentIssueServiceTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly FakeJiraClient _client = new("https://jira.test", "an");
    private readonly JiraSession _session;

    public AgentIssueServiceTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        foreach (var id in new[] { "an", "binh" })
        {
            _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }

        _session = new JiraSession { BaseUrl = "https://jira.test", Username = "an", Client = _client };
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private AgentIssueService Service(string user = "an") =>
        new(_db, new TestAccess.JiraPerson { UserId = user }, new JiraWorkService(JiraStatisticsSyncTests.Catalogs.Create()), new TestTexts<ToolboxWeb.Web.SharedResource>());

    private async Task<List<JiraWorkIssue>> AllAsync(string jql) => (await _client.SearchWorkAsync(jql, 1000)).Issues;

    [Fact]
    public async Task Mine_are_the_issues_assigned_to_me_and_the_parents_of_my_subtasks()
    {
        var read = await Service().ReadAsync(_session, new AgentWorkJiraRequest());
        var own = (await AllAsync("issuetype in standardIssueTypes() AND assignee = currentUser() AND statusCategory != Done")).Select(x => x.Key).ToList();
        var parents = (await AllAsync("issuetype in subTaskIssueTypes() AND assignee = currentUser() AND statusCategory != Done")).Select(x => x.Parent).Distinct().ToList();
        Assert.NotEmpty(own);
        Assert.NotEmpty(parents);
        var known = (await AllAsync("issuetype in standardIssueTypes()")).Select(x => x.Key).ToList();
        Assert.Empty(own.Concat(parents.Intersect(known)).Except(read.Listed));
        Assert.All(read.Issues.Where(x => read.Listed.Contains(x.Key)), x => Assert.True(x.Mine || x.Subtasks.Any(y => y.Mine)));
        Assert.Equal(read.Issues.Count, read.Issues.Select(x => x.Key).Distinct().Count());
    }

    [Fact]
    public async Task Every_subtask_comes_with_its_person_whoever_that_is()
    {
        var read = await Service().ReadAsync(_session, new AgentWorkJiraRequest());
        var all = (await AllAsync("issuetype in subTaskIssueTypes()")).ToLookup(x => x.Parent);
        Assert.All(read.Issues, x => Assert.Equal(all[x.Key].Select(y => y.Key).Order(), x.Subtasks.Select(y => y.Key).Order()));
        Assert.Contains(read.Issues.SelectMany(x => x.Subtasks), x => !x.Mine && x.Assignee.Length > 0);
        Assert.Contains(read.Issues.SelectMany(x => x.Subtasks), x => x.Mine && x.EstimateHours > 0);
    }

    [Fact]
    public async Task Issues_with_files_are_read_too_and_one_Jira_does_not_know_is_left_out()
    {
        var done = (await AllAsync("issuetype in standardIssueTypes() AND statusCategory = Done"))[0].Key;
        var read = await Service().ReadAsync(_session, new AgentWorkJiraRequest { Keys = [done, "GONE-1", "not a key"] });
        Assert.Contains(done, read.Issues.Select(x => x.Key));
        Assert.DoesNotContain("GONE-1", read.Issues.Select(x => x.Key));
    }

    [Fact]
    public async Task A_query_that_finds_a_subtask_shows_its_parent_and_can_be_held_to_mine()
    {
        var other = (await AllAsync("issuetype in subTaskIssueTypes()")).First(x => x.AssigneeName != "an");
        var read = await Service().ReadAsync(_session, new AgentWorkJiraRequest { Jql = $"key = {other.Key}" });
        Assert.Equal([other.Parent], read.Listed);

        var foreign = (await AllAsync("issuetype in standardIssueTypes()")).Where(x => x.AssigneeName != "an" && !x.Project.StartsWith("EMSPRO", StringComparison.Ordinal)).Select(x => x.Key).ToList();
        var jql = $"key in ({string.Join(", ", foreign)})";
        var all = await Service().ReadAsync(_session, new AgentWorkJiraRequest { Jql = jql });
        var mine = await Service().ReadAsync(_session, new AgentWorkJiraRequest { Jql = jql, MineOnly = true });
        Assert.Equal(foreign.Order(), all.Listed.Order());
        Assert.True(mine.Listed.Count < all.Listed.Count);
        Assert.All(mine.Issues, x => Assert.Contains(x.Subtasks, y => y.Mine));
    }

    [Fact]
    public async Task What_was_chosen_is_kept_for_the_person_alone()
    {
        _db.PromptTemplates.AddRange(new PromptTemplate { UserId = "an", Name = "Ngắn", Content = "Viết ngắn." }, new PromptTemplate { UserId = "an", Name = "Có chỗ trống", Content = "Làm {{việc}}." }, new PromptTemplate { UserId = "binh", Name = "Của Bình", Content = "x" });
        await _db.SaveChangesAsync();
        var prompt = Assert.Single((await Service().GetChoicesAsync()).Prompts);
        Assert.Equal("Ngắn", prompt.Name);

        await Service().SaveChoiceAsync(new AgentWorkChoiceRequest { Key = "ABC-1", Workflow = "docs", Sources = ["web", "edu", "WEB"], PromptId = prompt.Id });
        await Service().SaveChoiceAsync(new AgentWorkChoiceRequest { Key = "ABC-1", Workflow = "docs", Sources = ["web"], PromptId = prompt.Id, Closed = true });
        var kept = Assert.Single((await Service().GetChoicesAsync()).Issues);
        Assert.Equal(("ABC-1", "docs", prompt.Id, true), (kept.Key, kept.Workflow, kept.PromptId, kept.ClosedAt is not null));
        Assert.Equal(["web"], kept.Sources);
        Assert.Empty((await Service("binh").GetChoicesAsync()).Issues);

        // Open again.
        Assert.Null((await Service().SaveChoiceAsync(new AgentWorkChoiceRequest { Key = "ABC-1" })).ClosedAt);
    }

    [Fact]
    public async Task A_choice_that_makes_no_sense_is_refused()
    {
        _db.PromptTemplates.Add(new PromptTemplate { UserId = "binh", Name = "Của Bình", Content = "x" });
        await _db.SaveChangesAsync();
        var foreign = _db.PromptTemplates.Single().Id;
        foreach (var request in new[] { null, new AgentWorkChoiceRequest { Key = "nope" }, new() { Key = "ABC-1", Workflow = "nine" }, new() { Key = "ABC-1", Sources = ["a,b"] }, new() { Key = "ABC-1", PromptId = foreign } })
        {
            await Assert.ThrowsAsync<AiUserException>(() => Service().SaveChoiceAsync(request));
        }

        Assert.Empty(_db.AgentIssues);
    }
}
