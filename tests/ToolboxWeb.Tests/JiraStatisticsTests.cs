using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>The figures of Statistics, over made-up issues.</summary>
public sealed class JiraStatisticsTests
{
    private static readonly DateTime Today = new(2026, 12, 25);   // a Friday
    private static int _number;

    private static DateTime Day(int month, int day, int hour = 0) => new(2026, month, day, hour, 0, 0);

    private static JiraStatLog Log(DateTime work, DateTime written, decimal hours = 2) => new(work.Date.AddHours(9), written, (long)(hours * 3600));

    /// <summary>Finished work: due, last worked on and closed on these days.</summary>
    private static JiraStatIssue Closed(DateTime? due, DateTime? worked, DateTime closed, string category = "EMS.MAINT", string status = "Done", DateTime? created = null, long estimate = 7200, string type = "Developing") => new()
    {
        Key = "T-" + ++_number, Category = category, Type = "Sub-task", Subtask = true, SubTaskType = type, Mine = true,
        Status = status, StatusCategory = "done", Created = created ?? closed.AddDays(-1), Due = due, EstimateSeconds = estimate, SpentSeconds = worked is null ? 0 : 7200,
        Logs = worked is null ? [] : [Log(worked.Value, closed)],
        Moves = [new JiraStatMove(closed, "In Progress", status, false, true)]
    };

    private static JiraStatIssue Open(DateTime? due, string status = "To Do", string type = "Sub-task", bool split = false) => new()
    {
        Key = "T-" + ++_number, Category = "EMS.MAINT", Type = type, Subtask = type == "Sub-task", Mine = true, Split = split,
        Status = status, StatusCategory = status == "To Do" ? "new" : "indeterminate", Created = Day(12, 1), Due = due
    };

    private static JiraStatistics Of(IReadOnlyList<JiraStatIssue> issues, string type = "year", string value = "2026", string scope = "EMS.MAINT", bool compare = true)
    {
        var period = JiraPeriod.Resolve(type, value, Today);
        return new JiraStatistics(issues, period, compare ? period.Before(Today) : null, scope, JiraRules.Default, Today);
    }

    // The figures the team's report showed for five people on 2026-12-25: on time / finished, late / open, points.
    [Theory]
    [InlineData(86, 786, 31, 37, 1.0)]
    [InlineData(442, 754, 46, 68, 5.3)]
    public void The_review_gives_the_points_of_the_report(int onTime, int finished, int late, int open, double points)
    {
        Assert.Equal((decimal)points, Math.Round(JiraStatistics.OnTimeScore(onTime, finished) + JiraStatistics.ControlScore(late, open), 1));
    }

    [Theory]
    [InlineData(0, 40, 6)]
    [InlineData(4, 40, 4.8)]
    [InlineData(5, 40, 3.6)]
    [InlineData(8, 40, 3.6)]
    [InlineData(9, 40, 2.4)]
    [InlineData(12, 40, 2.4)]
    [InlineData(13, 40, 1.2)]
    [InlineData(20, 40, 1.2)]
    [InlineData(21, 40, 0)]
    [InlineData(0, 0, 6)]
    public void Late_open_work_costs_points_in_steps(int late, int open, double points)
    {
        Assert.Equal((decimal)points, JiraStatistics.ControlScore(late, open));
    }

    [Fact]
    public void Finished_work_is_sorted_by_why_it_was_late()
    {
        var due = Day(3, 11);
        Assert.Equal(JiraStatistics.OnTime, JiraStatistics.ClosedGroup(Closed(due, due, Day(3, 11, 23))));
        Assert.Equal(JiraStatistics.ClosedLate, JiraStatistics.ClosedGroup(Closed(due, due, Day(3, 12, 8))));
        Assert.Equal(JiraStatistics.LateWork, JiraStatistics.ClosedGroup(Closed(due, Day(3, 12), Day(3, 12, 8))));
        Assert.Equal(JiraStatistics.NoLog, JiraStatistics.ClosedGroup(Closed(due, null, Day(3, 12, 8))));
        Assert.Equal(JiraStatistics.NoDue, JiraStatistics.ClosedGroup(Closed(null, due, Day(3, 11, 8))));
    }

    [Fact]
    public void Points_lost_and_kept_add_up()
    {
        var due = Day(3, 11);
        var issues = new List<JiraStatIssue>
        {
            Closed(due, due, due), Closed(due, due, Day(3, 12)), Closed(due, due, Day(3, 12)), Closed(null, due, due),
            Open(null), Open(null), Open(Day(12, 20)), Open(Day(12, 28)), Open(Day(12, 1), "Pending"), Open(Day(12, 1), "Ready To Test", "Story"),
            // Not counted: another category, created in another year, a story whose subtasks count, somebody else's.
            Closed(due, due, due, "DEPARTMENT"), Closed(due, due, Day(1, 5), created: new DateTime(2025, 12, 30)), Open(null, type: "Story", split: true),
            new() { Key = "T-0", Category = "EMS.MAINT", Subtask = true, Status = "To Do", StatusCategory = "new", Created = Day(5, 1) }
        };
        var review = Of(issues).Figures().Progress;
        Assert.Equal((4, 1, 4, 3, 2), (review.Done, review.OnTime, review.Open, review.OpenLate, review.OpenNoDue));
        Assert.Equal(2.25m, review.OnTimeScore);
        Assert.Equal(0m, review.ControlScore);
        Assert.Equal(6.75m, review.OnTimeScoreIfClosedThen);
        // With dates on the two that have none, one of four is late; settling one is enough for the next step.
        Assert.Equal(2.4m, review.ControlScoreWithDueDates);
        Assert.Equal((1, 1.2m), (review.ToNextStep, review.NextStepScore));
        Assert.Equal(15m, review.Score + review.Losses.Sum(x => x.Points));
        Assert.Equal(["open", JiraStatistics.ClosedLate, JiraStatistics.NoDue], review.Losses.Select(x => x.Cause));
    }

    [Fact]
    public void A_log_is_late_once_its_day_is_over()
    {
        var friday = Day(12, 18);
        Assert.Equal(JiraStatistics.SameDay, JiraStatistics.LogGroup(Log(friday, Day(12, 18, 23))));
        Assert.Equal(JiraStatistics.SameDay, JiraStatistics.LogGroup(Log(friday, Day(12, 17, 9))));
        Assert.Equal(JiraStatistics.NextDay, JiraStatistics.LogGroup(Log(friday, Day(12, 19, 23))));
        Assert.Equal(JiraStatistics.NextDay, JiraStatistics.LogGroup(Log(friday, Day(12, 21, 9))));
        Assert.Equal(JiraStatistics.Later, JiraStatistics.LogGroup(Log(friday, Day(12, 22, 0))));
        Assert.Equal(JiraStatistics.NextDay, JiraStatistics.LogGroup(Log(Day(12, 21), Day(12, 22, 0))));
    }

    [Fact]
    public void Hours_count_every_project_and_leave_today_out_of_the_missing_days()
    {
        var issue = Closed(null, null, Day(12, 23), "DEPARTMENT");
        issue.Logs = [Log(Day(12, 21), Day(12, 21, 18), 8), Log(Day(12, 22), Day(12, 23, 18), 5), Log(Day(12, 25), Day(12, 25, 9), 1)];
        var statistics = Of([issue], "week", "2026-W52");
        var figures = statistics.Figures();
        Assert.Equal((14m, 40m, 1, 2), (figures.Hours.Logged, figures.Hours.Expected, figures.Hours.ShortDays, figures.Hours.EmptyDays));
        Assert.Equal(33.3m, Math.Round(figures.Logs.LatePercent!.Value, 1));
        Assert.Equal([Day(12, 24), Day(12, 23)], statistics.Items("emptyDays", null)!.Rows.Select(x => x.Day!.Value));
        Assert.Equal(7, figures.Bars.Count);
        Assert.Equal((0m, 5m, 0m, 8m), (figures.Bars[1].SameDay, figures.Bars[1].NextDay, figures.Bars[1].Later, figures.Bars[1].Target));
    }

    [Fact]
    public void Reopened_counts_within_thirty_days_and_returned_only_from_a_check()
    {
        JiraStatIssue With(params JiraStatMove[] moves) => new()
        {
            Key = "T-" + ++_number, Category = "EMS.MAINT", Subtask = true, Mine = true, Status = "In Progress", StatusCategory = "indeterminate", Created = Day(1, 5), Moves = [.. moves]
        };
        var figures = Of([
            With(new(Day(2, 1), "In Progress", "Done", false, true), new(Day(2, 20), "Done", "In Progress", true, false)),
            With(new(Day(2, 1), "In Progress", "Done", false, true), new(Day(4, 20), "Done", "In Progress", true, false)),
            // Rejected by mistake and taken back.
            With(new(Day(2, 1), "To Do", "Rejected", false, true), new(Day(2, 1), "Rejected", "To Do", true, false)),
            With(new JiraStatMove(Day(2, 1), "In Testing", "In Developing", false, false)),
            With(new JiraStatMove(Day(2, 1), "In Testing", "Ready to Release", false, false)),
            Closed(null, null, Day(3, 1), status: "Rejected")
        ]).Figures();
        Assert.Equal(new JiraStatQuality(1, 1, 1), figures.Quality);
        // Rejected work was finished, but is neither on time nor late.
        Assert.Equal((1, 0), (figures.Volume.Done, figures.OnTime.Total));
    }

    [Fact]
    public void Estimates_are_compared_with_every_hour_logged()
    {
        var due = Day(3, 11);
        var estimates = Of([
            Closed(due, due, due, estimate: 7200), Closed(due, due, due, estimate: 3600), Closed(due, due, due, estimate: 10800), Closed(due, due, due, estimate: 0)
        ]).Figures().Estimates;
        Assert.Equal((4, 1, 1, 1, 1, 1m, 1m, 1m), (estimates.Total, estimates.Equal, estimates.Under, estimates.Over, estimates.None, estimates.UnderHours, estimates.OverHours, estimates.MedianDays));
    }

    [Fact]
    public async Task Every_figure_is_the_number_of_rows_in_its_list()
    {
        var jira = new FakeJiraClient("https://jira.example", "an");
        var issues = new List<JiraStatIssue>();
        foreach (var stories in new[] { false, true })
        {
            var refs = await jira.GetStatRefsAsync($"created >= \"{DateTime.Today.Year}-01-01\"", stories);
            issues.AddRange(await jira.GetStatIssuesAsync(refs.Select(x => x.Key).ToList(), "an", new HashSet<string>()));
        }

        foreach (var (type, scope) in new[] { ("year", "EMS.MAINT"), ("year", "*"), ("month", "*"), ("week", "EMS.MAINT") })
        {
            var period = JiraPeriod.Resolve(type, null, DateTime.Today);
            var statistics = new JiraStatistics(issues, period, period.Before(DateTime.Today), scope, JiraRules.Default, DateTime.Today);
            var f = statistics.Figures();
            int Rows(string metric, string? group = null, string? value = null) => statistics.Items(metric, value)!.Rows.Count(x => group is null || x.Group == group);

            Assert.Equal(f.Logs.Total, Rows("logs"));
            Assert.Equal(f.Logs.NextDay, Rows("logs", "nextDay"));
            Assert.Equal(f.Logs.Later, Rows("logs", "later"));
            Assert.Equal(f.Logs.Total, f.Bars.Sum(x => Rows("bar", null, x.Key)));
            Assert.Equal(f.Hours.Logged, f.Bars.Sum(x => x.SameDay + x.NextDay + x.Later));
            Assert.Equal(f.Hours.Logged, statistics.Items("hours", null)!.Rows.Sum(x => x.Hours));
            Assert.Equal((f.Hours.ShortDays, f.Hours.EmptyDays), (Rows("shortDays"), Rows("emptyDays")));
            Assert.Equal((f.OnTime.Total, f.OnTime.OnTime), (Rows("onTime"), Rows("onTime", "onTime")));
            Assert.Equal((f.Volume.Done, f.Volume.Received), (Rows("done"), Rows("received")));
            Assert.Equal(f.Backlog, new JiraStatBacklog(Rows("open") - Rows("open", "waiting"), Rows("open", "overdue"), Rows("open", "openNoDue"), Rows("open", "waiting")));
            Assert.Equal(f.Quality, new JiraStatQuality(Rows("quality", "reopened"), Rows("quality", "returned"), Rows("quality", "rejected")));
            Assert.Equal((f.Progress.Done, f.Progress.OnTime, f.Progress.Open), (Rows("reviewDone"), Rows("reviewDone", "onTime"), Rows("reviewOpen")));
            Assert.All(f.Progress.Losses.Where(x => x.Cause != "open"), x => Assert.Equal(x.Count, Rows("reviewDone", x.Cause)));
            Assert.Equal((f.Estimates.Total, f.Estimates.Equal, f.Estimates.Over, f.Estimates.Under, f.Estimates.None),
                (Rows("estimate"), Rows("estimate", "equal"), Rows("estimate", "over"), Rows("estimate", "under"), Rows("estimate", "none")));
            Assert.All(f.Types, x => Assert.Equal(x.Count, Rows("type", null, x.Issue ? JiraStatistics.IssueType : x.Type)));
            Assert.Equal(f.UntypedCount, Rows("type", null, ""));
        }

        Assert.Null(Of(issues).Items("nonsense", null));
    }

    [Fact]
    public void A_running_period_is_compared_with_as_much_of_the_one_before()
    {
        var month = JiraPeriod.Resolve("month", "2026-12", Today).Before(Today);
        Assert.Equal((Day(11, 1), Day(11, 25)), (month.Start, month.End));
        var past = JiraPeriod.Resolve("month", "2026-03", Today).Before(Today);
        Assert.Equal((Day(2, 1), Day(2, 28)), (past.Start, past.End));
        Assert.Equal([2026, 2027], JiraPeriod.Resolve("week", "2026-W53", Today).Years);
        Assert.Equal("2026-W52", JiraPeriod.Resolve("week", "nonsense", Today).Value);
        Assert.Equal("2026-W52", JiraPeriod.Resolve(null, "2026-W60", Today).Value);
        Assert.Null(Of([], compare: false).Figures().Logs.PreviousLatePercent);
    }

    [Fact]
    public void The_scope_falls_back_to_the_review_category_then_to_every_project()
    {
        Assert.Equal("EMS.MAINT", JiraStatistics.PickScope(null, ["DEPARTMENT", "EMS.MAINT"]));
        Assert.Equal("DEPARTMENT", JiraStatistics.PickScope("department", ["DEPARTMENT", "EMS.MAINT"]));
        Assert.Equal("EMS.MAINT", JiraStatistics.PickScope("gone", ["DEPARTMENT", "EMS.MAINT"]));
        Assert.Equal("*", JiraStatistics.PickScope(null, ["DEPARTMENT"]));
        Assert.Equal("*", JiraStatistics.PickScope("*", ["EMS.MAINT"]));
    }
}

/// <summary>The sync of Statistics on an in-memory SQLite database built by the real migrations, over a made-up Jira.</summary>
public sealed class JiraStatisticsSyncTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly JiraStatSyncRuns _runs = new();
    private readonly Jira _jira = Jira.Create();
    private readonly JiraPeriod _year = JiraPeriod.Year(2026);

    public JiraStatisticsSyncTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        foreach (var id in new[] { "an", "binh" })
        {
            _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({id}, {id}, 0, 0, 0, 0, 0)""");
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private JiraStatisticsService Service(string user = "an") => new(_db, new User(user), Catalogs.Create(), _runs, new Clock());

    private JiraSession Session => new() { BaseUrl = "https://Jira.example/", Client = _jira.Client };

    [Fact]
    public async Task Nothing_is_read_before_the_first_sync()
    {
        var answer = await Service().GetAsync(Session.BaseUrl, _year, null);
        Assert.Null(answer.Figures);
        Assert.Null(answer.SyncedAt);
        Assert.Equal([2026], answer.MissingYears);
        Assert.Null(await Service().GetItemsAsync(Session.BaseUrl, _year, null, "done", null));
        Assert.Empty(_jira.Calls);
    }

    [Fact]
    public async Task The_next_sync_reads_only_what_changed_and_forgets_what_is_gone()
    {
        _jira.Put("T-1", "a");
        _jira.Put("T-2", "a");
        _jira.Put("T-3", "a");
        Assert.True(await Service().SyncAsync(Session, _year, full: false));
        Assert.Equal(["T-1", "T-2", "T-3"], _jira.Read);

        _jira.Put("T-2", "b");
        _jira.Put("T-4", "a");
        _jira.Issues.Remove("T-3");
        _jira.Read.Clear();
        Assert.True(await Service().SyncAsync(Session, _year, full: false));
        Assert.Equal(["T-2", "T-4"], _jira.Read.Order());
        var rows = (await Service().GetItemsAsync(Session.BaseUrl, _year, null, "received", null))!.Rows;
        Assert.Equal(["T-1", "T-2", "T-4"], rows.Select(x => x.Key).Order());
        Assert.Equal("summary b", rows.Single(x => x.Key == "T-2").Summary);

        _jira.Read.Clear();
        await Service().SyncAsync(Session, _year, full: true);
        Assert.Equal(3, _jira.Read.Count);
        Assert.Equal(1, await _db.JiraStatSnapshots.CountAsync());
    }

    [Fact]
    public async Task Reading_the_page_or_a_list_never_asks_jira()
    {
        _jira.Put("T-1", "a");
        await Service().SyncAsync(Session, _year, full: false);
        _jira.Calls.Clear();
        var month = JiraPeriod.Resolve("month", "2026-11", new DateTime(2026, 12, 25));
        Assert.Equal(1, (await Service().GetAsync(Session.BaseUrl, month, null)).Figures!.Volume.Received);
        Assert.Single((await Service().GetItemsAsync(Session.BaseUrl, month, null, "received", null))!.Rows);
        Assert.Empty(_jira.Calls);
    }

    [Fact]
    public async Task A_failed_sync_keeps_what_was_there()
    {
        _jira.Put("T-1", "a");
        await Service().SyncAsync(Session, _year, full: false);
        _jira.Put("T-2", "a");
        _jira.Fails = true;
        await Assert.ThrowsAnyAsync<Exception>(() => Service().SyncAsync(Session, _year, full: false));
        Assert.Equal(1, (await Service().GetAsync(Session.BaseUrl, _year, null)).IssueCount);
        // And the next one may start.
        _jira.Fails = false;
        Assert.True(await Service().SyncAsync(Session, _year, full: false));
        Assert.Equal(2, (await Service().GetAsync(Session.BaseUrl, _year, null)).IssueCount);
    }

    [Fact]
    public async Task Two_syncs_of_one_person_do_not_run_together()
    {
        Assert.True(_runs.TryStart("an"));
        Assert.False(await Service().SyncAsync(Session, _year, full: false));
        Assert.True(await Service("binh").SyncAsync(Session, _year, full: false));
    }

    [Fact]
    public async Task People_see_only_their_own_work_and_another_jira_starts_empty()
    {
        _jira.Put("T-1", "a");
        await Service().SyncAsync(Session, _year, full: false);
        Assert.Null((await Service("binh").GetAsync(Session.BaseUrl, _year, null)).Figures);
        Assert.Null((await Service().GetAsync("https://other.example", _year, null)).Figures);
        Assert.NotNull((await Service().GetAsync("https://jira.example", _year, null)).Figures);
    }

    [Fact]
    public async Task A_story_with_subtasks_is_left_out_and_counts_again_when_they_are_gone()
    {
        _jira.Put("S-1", "a", story: true, subtasks: 2);
        _jira.Put("S-2", "a", story: true);
        await Service().SyncAsync(Session, _year, full: false);
        Assert.Equal(["S-2"], (await Service().GetItemsAsync(Session.BaseUrl, _year, null, "received", null))!.Rows.Select(x => x.Key));

        // Jira does not touch "updated" of a story when a subtask is added to it.
        _jira.Put("S-1", "a", story: true);
        _jira.Put("S-2", "a", story: true, subtasks: 1);
        await Service().SyncAsync(Session, _year, full: false);
        Assert.Equal(["S-1"], (await Service().GetItemsAsync(Session.BaseUrl, _year, null, "received", null))!.Rows.Select(x => x.Key));
    }

    [Fact]
    public async Task A_week_between_two_years_reads_both_once_the_second_has_begun()
    {
        _jira.Put("T-1", "a");
        // On 2026-12-25 the year 2027 has not begun.
        await Service().SyncAsync(Session, JiraPeriod.Resolve("week", "2026-W53", new DateTime(2026, 12, 25)), full: false);
        Assert.Equal([2026], await _db.JiraStatSnapshots.Select(x => x.Year).ToListAsync());
        await Service().SyncAsync(Session, JiraPeriod.Resolve("week", "2025-W01", new DateTime(2026, 12, 25)), full: false);
        Assert.Equal([2024, 2025, 2026], await _db.JiraStatSnapshots.Select(x => x.Year).Order().ToListAsync());
    }

    [Fact]
    public async Task An_issue_is_read_as_jira_sends_it()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add(address + "/");
        listener.Start();
        var asked = new List<string>();
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 3; i++)
            {
                var context = await listener.GetContextAsync();
                var path = context.Request.Url!.AbsolutePath;
                asked.Add(path);
                const string log = """{"author":{"name":"AN"},"started":"2026-03-11T01:00:00.000+0000","created":"2026-03-11T17:30:00.000+0000","timeSpentSeconds":3600}""";
                var body = path.EndsWith("/field") ? """[{"id":"customfield_1","name":"Sub-task Type","custom":true,"schema":{"custom":"x"}}]"""
                    : path.EndsWith("/worklog") ? $$"""{"total":2,"worklogs":[{{log}},{"author":{"name":"binh"},"started":"2026-03-11T01:00:00.000+0000","timeSpentSeconds":60}]}"""
                    : """
                      {"total":1,"issues":[{"key":"T-1","fields":{"summary":"Made up","project":{"key":"T","projectCategory":{"name":"EMS.MAINT"}},
                      "issuetype":{"name":"Sub-task ","subtask":true},"status":{"name":"Done","statusCategory":{"key":"done"}},"assignee":{"name":"an"},
                      "created":"2026-03-10T18:00:00.000+0000","updated":"2026-03-12T01:00:00.000+0000","duedate":"2026-03-11","customfield_1":{"value":"Developing "},
                      "timetracking":{"originalEstimateSeconds":7200,"timeSpentSeconds":3660},"worklog":{"total":2,"worklogs":[]}},
                      "changelog":{"histories":[{"created":"2026-03-12T01:00:00.000+0000","items":[{"field":"status","from":"1","fromString":"To Do","to":"9","toString":"Done"}]}]}}]}
                      """;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
                context.Response.Close();
            }
        });

        using var jira = JiraClient.WithToken(address, "made-up");
        var issue = Assert.Single(await jira.GetStatIssuesAsync(["T-1"], "an", new HashSet<string> { "9" }));
        Assert.Contains("/rest/api/2/issue/T-1/worklog", asked);
        Assert.Equal(("EMS.MAINT", "Sub-task", true, "Developing", true), (issue.Category, issue.Type, issue.Subtask, issue.SubTaskType, issue.Mine));
        // Vietnam is seven hours ahead: created on the 11th, written just after midnight on the 12th.
        Assert.Equal(new DateTime(2026, 3, 11, 1, 0, 0), issue.Created);
        var own = Assert.Single(issue.Logs);
        Assert.Equal((new DateTime(2026, 3, 11, 8, 0, 0), new DateTime(2026, 3, 12, 0, 30, 0), 3600L), (own.Started, own.Created, own.Seconds));
        Assert.Equal(new JiraStatMove(new DateTime(2026, 3, 12, 8, 0, 0), "To Do", "Done", false, true), Assert.Single(issue.Moves));
        Assert.Equal(JiraStatistics.ClosedLate, JiraStatistics.ClosedGroup(issue));
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);
    }

    private sealed class User(string id) : ICurrentUserService
    {
        public string UserId => id;
        public string? UserName => id;
        public string? DisplayName => id;
        public bool IsAuthenticated => true;
        public string AuthSource => "Jira";
        public bool IsJiraUser => true;
        public string? JiraBaseUrl => null;
        public string? JiraUsername => id;
    }

    /// <summary>A Jira that knows only what a sync asks for; any other call fails the test.</summary>
    public class Jira : DispatchProxy
    {
        public IJiraClient Client { get; private set; } = null!;
        public SortedDictionary<string, (JiraStatIssue Issue, bool Story, int Subtasks)> Issues { get; } = new(StringComparer.Ordinal);
        public List<string> Read { get; } = [];
        public List<string> Calls { get; } = [];
        public bool Fails { get; set; }

        public static Jira Create()
        {
            var client = Create<IJiraClient, Jira>();
            var jira = (Jira)(object)client;
            jira.Client = client;
            return jira;
        }

        public void Put(string key, string updated, bool story = false, int subtasks = 0) => Issues[key] = (new JiraStatIssue
        {
            Key = key, Summary = "summary " + updated, Updated = updated, Mine = true, Subtask = !story, Type = story ? "Story" : "Sub-task",
            Status = "To Do", StatusCategory = "new", Created = new DateTime(2026, 11, 5)
        }, story, subtasks);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add(method!.Name);
            switch (method.Name)
            {
                case nameof(IJiraClient.GetMyNameAsync): return Task.FromResult("an");
                case nameof(IJiraClient.GetStatusesAsync): return Task.FromResult(new List<JiraCatalogStatus> { new("9", "Done", "done") });
                case nameof(IJiraClient.GetStatRefsAsync):
                    var stories = (bool)args![1]!;
                    return Task.FromResult(Issues.Values.Where(x => x.Story == stories).Select(x => new JiraStatRef(x.Issue.Key, x.Issue.Updated, x.Subtasks)).ToList());
                case nameof(IJiraClient.GetStatIssuesAsync):
                    if (Fails)
                    {
                        return Task.FromException<List<JiraStatIssue>>(new HttpRequestException("made up"));
                    }

                    var keys = (IReadOnlyList<string>)args![0]!;
                    lock (Read)
                    {
                        Read.AddRange(keys);
                    }

                    return Task.FromResult(keys.Select(x => Issues[x].Issue).ToList());
                default: throw new NotSupportedException(method.Name);
            }
        }
    }

    public class Catalogs : DispatchProxy
    {
        public static IJiraCatalogService Create() => Create<IJiraCatalogService, Catalogs>();

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name == nameof(IJiraCatalogService.GetRulesAsync)
            ? Task.FromResult(JiraRules.Default)
            : throw new NotSupportedException(method.Name);
    }
}
