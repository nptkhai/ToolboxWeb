using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>What the Schedule screen is told about past days: hours by the day of the log, and how far back a log goes.</summary>
public sealed class JiraPastLogsTests
{
    private readonly FakeJiraClient _jira = new("https://jira.test", "an");
    private readonly JiraWorklogService _service = new(new Catalogs(), null!, new TestTexts<SharedResource>(), NullLogger<JiraWorklogService>.Instance);

    private static JiraSession SessionOf(IJiraClient client) => new() { BaseUrl = "https://jira.test", Client = client };

    [Theory]
    [InlineData("2026-12-25", "2026-11-23")]
    [InlineData("2026-12-21", "2026-11-23")]
    [InlineData("2026-12-27", "2026-11-23")]
    [InlineData("2026-12-28", "2026-11-30")]
    public void Logs_are_read_from_the_monday_of_the_first_week_that_can_be_opened(string today, string first) =>
        Assert.Equal(DateTime.Parse(first), JiraScheduleService.FirstDay(DateTime.Parse(today)));

    [Fact]
    public async Task A_past_day_holds_what_the_log_dialog_says_was_logged_on_it()
    {
        var session = SessionOf(_jira);
        // A log made now counts as well, on an issue that is due on another day.
        await _jira.AddWorklogAsync(new JiraNewLog { IssueKey = "HUFI-235", Started = AppClock.Today.AddDays(-1).AddHours(13), Seconds = 5400, Comment = "x", Remaining = JiraLogRemaining.Auto });

        var from = JiraScheduleService.FirstDay(AppClock.Today);
        var past = await _service.GetPastAsync(session, from, []);

        Assert.Equal(from.ToString("yyyy-MM-dd"), past.From);
        Assert.Contains(past.Logs, x => x == new JiraPastLog(AppClock.Today.AddDays(-1).ToString("yyyy-MM-dd"), "HUFI-235", 5400));
        Assert.Equal(past.Logs.Count, past.Logs.Select(x => (x.Date, x.Key)).Distinct().Count());
        for (var day = from; day <= AppClock.Today; day = day.AddDays(1))
        {
            var one = await _service.GetDayAsync(session, day);
            Assert.Equal(one.Logs.Sum(x => x.Seconds), past.Logs.Where(x => x.Date == one.Date).Sum(x => x.Seconds));
        }

        Assert.DoesNotContain(past.Logs, x => string.CompareOrdinal(x.Date, AppClock.Today.ToString("yyyy-MM-dd")) > 0);
    }

    [Fact]
    public async Task The_limit_is_told_per_project_and_a_project_without_one_is_left_out()
    {
        var past = await _service.GetPastAsync(SessionOf(_jira), AppClock.Today, ["VLUM-1", "HITUM-2", "DNTUM-3"]);
        Assert.Equal(new Dictionary<string, int> { ["VLUM"] = 1, ["HITUM"] = 1 }, past.DaysBack);
    }

    /// <summary>No limit and an unread one are not the same: the page takes no work on past days without an answer, the log dialog lets Jira decide.</summary>
    [Fact]
    public async Task Limits_that_cannot_be_read_are_told_apart_from_no_limit()
    {
        var session = SessionOf(Refusing.Around(_jira, nameof(IJiraClient.GetLogDaysBackAsync)));
        var past = await _service.GetPastAsync(session, JiraScheduleService.FirstDay(AppClock.Today), ["VLUM-1"]);
        Assert.Null(past.DaysBack);
        Assert.NotEmpty(past.Logs);

        var form = await _service.GetFormAsync(session, ["HUFI-235"]);
        Assert.Empty(form.DaysBack);
    }

    /// <summary>The sample Jira, with one call that fails.</summary>
    public class Refusing : DispatchProxy
    {
        private IJiraClient _inner = null!;
        private string _method = string.Empty;

        public static IJiraClient Around(IJiraClient inner, string method)
        {
            var proxy = Create<IJiraClient, Refusing>();
            ((Refusing)(object)proxy)._inner = inner;
            ((Refusing)(object)proxy)._method = method;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == _method ? throw new HttpRequestException("No answer.") : targetMethod.Invoke(_inner, args);
    }

    private sealed class Catalogs : IJiraCatalogService
    {
        public Task<JiraRules> GetRulesAsync(string baseUrl, CancellationToken cancellationToken = default) => Task.FromResult(JiraRules.Default);
        public Task<JiraCatalogState> GetStateAsync(string baseUrl, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<JiraCatalogState> SyncAsync(JiraSession session, JiraCatalogSyncRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<JiraCatalogSettings> SaveSettingsAsync(string baseUrl, JiraCatalogSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<JiraUser>?> GetUsersAsync(string baseUrl, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<JiraWorkflowLookup?> GetWorkflowsAsync(string baseUrl, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
