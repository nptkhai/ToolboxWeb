using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;
using ToolboxWeb.Web.Extensions;
using ToolboxWeb.Web.Infrastructure.Time;

namespace ToolboxWeb.Web.Controllers;

[Authorize(Policy = "JiraOnly")]
public class JiraController : Controller
{
    private const string MySubtasksBaseJql =
        "assignee = currentUser() AND issuetype in subTaskIssueTypes()";

    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraDueDateService _dueDates;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;
    private readonly IJiraCatalogService _catalogs;
    private readonly IJiraStatisticsService _statistics;
    private readonly JiraStatSyncRuns _syncRuns;

    public JiraController(
        IJiraAuthService jiraAuth,
        IJiraDueDateService dueDates,
        ICurrentUserService currentUser,
        IStringLocalizer<SharedResource> localizer,
        AppModeInfo mode,
        IDesktopJiraService desktopJira,
        IJiraCatalogService catalogs,
        IJiraStatisticsService statistics,
        JiraStatSyncRuns syncRuns)
    {
        _statistics = statistics;
        _syncRuns = syncRuns;
        _catalogs = catalogs;
        _jiraAuth = jiraAuth;
        _dueDates = dueDates;
        _currentUser = currentUser;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    /// <summary>Old addresses of Statistics and Task management (bookmarks, installed apps): permanent redirect, query kept.</summary>
    [HttpGet("/" + ToolboxRouteSlugs.LegacyPages.JiraDashboard)]
    [HttpGet("/" + ToolboxRouteSlugs.LegacyPages.JiraDashboardHtml)]
    [AllowAnonymous]
    public IActionResult LegacyDashboard() =>
        RedirectPermanent((Url.RouteUrl(ToolboxRouteSlugs.RouteNames.JiraDashboardHtml) ?? "/" + ToolboxRouteSlugs.HtmlPages.JiraDashboard) + Request.QueryString);

    [HttpGet("/" + ToolboxRouteSlugs.LegacyPages.JiraWorklist)]
    [HttpGet("/" + ToolboxRouteSlugs.LegacyPages.JiraWorklistHtml)]
    [AllowAnonymous]
    public IActionResult LegacyWorklist() =>
        RedirectPermanent((Url.RouteUrl(ToolboxRouteSlugs.RouteNames.JiraWorklistHtml) ?? "/" + ToolboxRouteSlugs.HtmlPages.JiraWorklist) + Request.QueryString);

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraDashboard)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraDashboard, Name = ToolboxRouteSlugs.RouteNames.JiraDashboardHtml)]
    public async Task<IActionResult> DashboardPage([FromQuery] JiraStatisticsQuery query)
    {
        var session = await GetSessionOrRedirectAsync();
        if (session is null)
        {
            return RedirectToLogin();
        }

        return View("Dashboard", new JiraDashboardPageViewModel
        {
            Session = BuildSessionSummary(session),
            Statistics = await ReadStatisticsAsync(session, query)
        });
    }

    /// <summary>Issue search (/search.html): the earlier search and board, until the new page of JiraSearchController is written.</summary>
    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraSearch)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraSearch, Name = ToolboxRouteSlugs.RouteNames.JiraSearchHtml)]
    public async Task<IActionResult> SearchPage()
    {
        var session = await GetSessionOrRedirectAsync();
        if (session is null)
        {
            return RedirectToLogin();
        }

        return View("Worklist", await BuildWorklistPageModelAsync(session, new JiraSearchRequest
        {
            Assignee = "currentUser()",
            FromDate = AppClock.Today,
            ToDate = AppClock.Today
        }));
    }

    [HttpGet]
    public async Task<IActionResult> Status()
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        return Json(JiraApiResponse<object>.Ok(BuildSessionSummary(session)));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Logout()
    {
        await _jiraAuth.SignOutAsync(HttpContext);
        return Json(JiraApiResponse<object>.Ok(new { }));
    }

    /// <summary>The figures of Statistics for a period, from the last sync; never asks Jira.</summary>
    [HttpGet]
    public async Task<IActionResult> Dashboard([FromQuery] JiraStatisticsQuery query)
    {
        var session = await GetSessionOrSignOutAsync();
        return session is null
            ? Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value))
            : Json(JiraApiResponse<object>.Ok(await ReadStatisticsAsync(session, query)));
    }

    /// <summary>The list behind one figure, read when the person opens it.</summary>
    [HttpGet]
    public async Task<IActionResult> DashboardItems([FromQuery] JiraStatisticsQuery query, string? metric, string? value)
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        var period = JiraPeriod.Resolve(query.PeriodType, query.PeriodValue, AppClock.Today);
        var items = await _statistics.GetItemsAsync(session.BaseUrl, period, query.Scope, metric, value, HttpContext.RequestAborted);
        return Json(items is null
            ? JiraApiResponse<object>.Fail(_localizer["Jira.Stats.ItemsFailed"].Value)
            : JiraApiResponse<object>.Ok(items));
    }

    /// <summary>Reads the person's work of the period's year from Jira, keeps it and answers with the new figures.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncDashboard([FromBody] JiraStatSyncRequest? request)
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request is null)
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            var period = JiraPeriod.Resolve(request.PeriodType, request.PeriodValue, AppClock.Today);
            if (!await _statistics.SyncAsync(session, period, request.Full, HttpContext.RequestAborted))
            {
                return Json(JiraApiResponse<object>.Fail(_localizer["Jira.Stats.SyncRunning"].Value));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Jira.Stats.Sync.Failed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value)));
        }

        return Json(JiraApiResponse<object>.Ok(await ReadStatisticsAsync(session, request)));
    }

    /// <summary>How far the running sync of Statistics is, in issues, or null when none runs.</summary>
    [HttpGet]
    public IActionResult SyncProgress()
    {
        var progress = _syncRuns.Get(_currentUser.UserId);
        return Json(JiraApiResponse<object?>.Ok(progress is { } p ? new { done = p.Done, total = p.Total } : null));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Search([FromBody] JiraSearchRequest request)
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request is null)
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.SearchFailed"].Value));
        }

        var invalid = JiraQueryBuilder.Validate(
            request,
            _localizer["Jira.Search.AssigneeRequired"].Value,
            _localizer["Jira.Search.DateOrder"].Value);
        if (invalid is not null)
        {
            return Json(JiraApiResponse<object>.Fail(invalid));
        }

        try
        {
            var jql = JiraQueryBuilder.Build(request, _localizer["Jira.Search.AssigneeRequired"].Value);
            var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
            var issues = await session.Client.SearchIssuesAsync(jql);
            return Json(JiraApiResponse<object>.Ok(JiraSearchResults.Build(issues, jql, AppClock.Today, rules)));
        }
        catch (Exception ex)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Jira.SearchFailed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value)));
        }
    }

    /// <summary>Writes due dates moved on the board to Jira; answers with one result per issue.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateDueDates([FromBody] JiraDueDateUpdateRequest? request)
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request?.Changes is not { Count: > 0 })
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.Save.Invalid"].Value));
        }

        var results = await _dueDates.UpdateAsync(session.Client, _currentUser.UserId, request.Changes, HttpContext.RequestAborted);
        return Json(JiraApiResponse<object>.Ok(results));
    }

    [HttpGet]
    public async Task<IActionResult> Filters()
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await session.Client.GetFavouriteFiltersAsync()));
        }
        catch (Exception ex)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Jira.FiltersFailed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value)));
        }
    }

    [HttpGet]
    public async Task<IActionResult> Users()
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await session.Client.GetUsersAsync()));
        }
        catch (Exception ex)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Jira.UsersFailed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value)));
        }
    }

    [HttpGet]
    public async Task<IActionResult> TaskBoard([FromQuery] JiraStatisticsQuery query)
    {
        var session = await GetSessionOrSignOutAsync();
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        var period = JiraPeriod.Resolve(query.PeriodType, query.PeriodValue, AppClock.Today);
        var jql = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{MySubtasksBaseJql} AND duedate >= \"{period.Start:yyyy-MM-dd}\" AND duedate <= \"{period.End:yyyy-MM-dd}\" ORDER BY duedate ASC");

        string? errorMessage = null;
        IReadOnlyList<JiraDashboardRowViewModel> rows = [];

        try
        {
            var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
            var issues = await session.Client.SearchIssuesAsync(jql, includeWorklogs: true);
            rows = MapSubtaskRows(issues, rules);
        }
        catch (Exception ex)
        {
            errorMessage = JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Jira.TaskBoard.Error"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value);
        }

        var filter = BuildFilter(period);

        return Json(JiraApiResponse<object>.Ok(new
        {
            filter,
            rows,
            errorMessage
        }));
    }

    /// <summary>
    /// Hours the user logged in Jira today, for the card on the personal overview. The card only
    /// asks when a Jira session is open, so a missing session is a plain "no data".
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> TodayHours()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        var today = AppClock.Today;
        try
        {
            var rules = await _catalogs.GetRulesAsync(session.BaseUrl);
            var issues = await session.Client.SearchIssuesAsync(
                string.Create(CultureInfo.InvariantCulture, $"worklogAuthor = currentUser() AND worklogDate = \"{today:yyyy-MM-dd}\""),
                includeWorklogs: true);
            return Json(JiraApiResponse<object>.Ok(new
            {
                hours = JiraDashboardMetrics.LoggedHours(issues, today, today, session.Username, rules),
                target = JiraDashboardMetrics.IsWorkingDay(today) ? rules.HoursPerDay : 0m
            }));
        }
        catch (Exception ex)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["Dashboard.JiraHoursFailed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value)));
        }
    }

    private static IReadOnlyList<JiraDashboardRowViewModel> MapSubtaskRows(IReadOnlyList<JiraIssue> issues, JiraRules rules)
    {
        return issues.Select((issue, index) =>
        {
            var subTaskKey = issue.IssueKey ?? string.Empty;
            var status = issue.Status ?? string.Empty;
            var estimateHours = rules.EstimateHours(issue);
            var loggedHours = issue.Worklogs.Sum(rules.Hours);
            var daysOverdue = rules.DaysOverdue(issue, AppClock.Today);

            return new JiraDashboardRowViewModel
            {
                Index = index + 1,
                Project = DeriveProject(subTaskKey),
                SubTaskKey = subTaskKey,
                SubTaskSummary = issue.Summary ?? string.Empty,
                IssueKey = issue.Parent ?? string.Empty,
                IssueSummary = issue.ParentSummary ?? string.Empty,
                Status = status,
                StatusTone = rules.Tone(issue),
                IsWaiting = rules.IsWaiting(status),
                SubTaskType = issue.SubTaskType ?? string.Empty,
                DueDate = issue.DueDate,
                CreateDate = issue.CreateDate,
                DueDateText = issue.DueDate.ToDisplayDate(),
                EstimateTimeText = FormatHours(estimateHours),
                LoggedTimeText = FormatHours(loggedHours),
                EstimateHours = estimateHours,
                LoggedHours = loggedHours,
                TotalLoggedHours = loggedHours,
                IsOverdue = daysOverdue > 0,
                DaysOverdue = daysOverdue
            };
        }).ToArray();
    }

    // The Search tab runs its searches through POST /Jira/Search; the page only brings the saved
    // filters and users for the form.
    private async Task<JiraWorklistPageViewModel> BuildWorklistPageModelAsync(JiraSession session, JiraSearchRequest search)
    {
        return new JiraWorklistPageViewModel
        {
            Session = BuildSessionSummary(session),
            Search = search,
            Filters = await SafeFiltersAsync(session),
            Users = await _catalogs.GetUsersAsync(session.BaseUrl) ?? await SafeUsersAsync(session)
        };
    }

    private JiraSessionSummaryViewModel BuildSessionSummary(JiraSession session)
    {
        return new JiraSessionSummaryViewModel
        {
            DisplayName = session.DisplayName,
            Username = session.Username,
            BaseUrl = session.BaseUrl,
            LoginAt = session.LoginAt,
            ExpiresAt = session.ExpiresAt
        };
    }

    private async Task<JiraStatisticsViewModel> ReadStatisticsAsync(JiraSession session, JiraStatisticsQuery query)
    {
        var period = JiraPeriod.Resolve(query.PeriodType, query.PeriodValue, AppClock.Today);
        var statistics = await _statistics.GetAsync(session.BaseUrl, period, query.Scope, HttpContext.RequestAborted);
        statistics.Filter = BuildFilter(period);
        return statistics;
    }

    private JiraDashboardFilterViewModel BuildFilter(JiraPeriod period)
    {
        return new JiraDashboardFilterViewModel
        {
            PeriodType = period.Type,
            PeriodValue = period.Value,
            DayValue = period.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WeekValue = $"{ISOWeek.GetYear(period.Start)}-W{ISOWeek.GetWeekOfYear(period.Start):00}",
            MonthValue = period.Start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            YearValue = period.Start.Year.ToString(CultureInfo.InvariantCulture),
            RangeLabel = period.Type == "day"
                ? _localizer["Jira.Dashboard.RangeDay", period.Start.ToDisplayDate()].Value
                : _localizer["Jira.Dashboard.RangePeriod", period.Start.ToDisplayDate(), period.End.ToDisplayDate()].Value
        };
    }

    private static string DeriveProject(string subTaskKey)
    {
        if (string.IsNullOrWhiteSpace(subTaskKey))
        {
            return "-";
        }

        var dashIndex = subTaskKey.IndexOf('-', StringComparison.Ordinal);
        return dashIndex > 0 ? subTaskKey[..dashIndex] : subTaskKey;
    }

    private static string FormatHours(decimal hours, bool dashWhenZero = true)
    {
        if (hours <= 0)
        {
            return dashWhenZero ? "-" : 0m.ToDisplayNumber();
        }

        // Follows the UI culture: 17,5 in vi-VN, 17.5 in en-US.
        return hours.ToDisplayNumber();
    }

    private async Task<JiraSession?> GetSessionOrRedirectAsync()
    {
        return await GetSessionOrSignOutAsync();
    }

    private async Task<JiraSession?> GetSessionOrSignOutAsync()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is not null)
        {
            return session;
        }

        if (_mode.IsDesktop)
        {
            // No sign-in page on a desktop: Settings says whether Jira is not set up or what failed.
            var status = _desktopJira.GetStatus();
            if (status.Configured)
            {
                TempData[TempDataKeys.ErrorMessage] = status.LastError ?? _localizer["Settings.Jira.Unreachable"].Value;
            }
            else
            {
                TempData[TempDataKeys.InfoMessage] = _localizer["Settings.Jira.Required"].Value;
            }

            return null;
        }

        await _jiraAuth.SignOutAsync(HttpContext);
        TempData["ErrorMessage"] = _localizer["Jira.SessionExpired"].Value;
        return null;
    }

    private IActionResult RedirectToLogin()
    {
        var returnUrl = $"{Request.Path}{Request.QueryString}";
        if (_mode.IsDesktop)
        {
            return RedirectToRoute(ToolboxRouteSlugs.RouteNames.SettingsHtml, new { returnUrl });
        }

        return RedirectToPage("/Account/Login", new
        {
            area = "Identity",
            returnUrl
        });
    }

    private static async Task<IReadOnlyList<JiraFilter>> SafeFiltersAsync(JiraSession session)
    {
        try
        {
            return await session.Client.GetFavouriteFiltersAsync();
        }
        catch
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<JiraUser>> SafeUsersAsync(JiraSession session)
    {
        try
        {
            return await session.Client.GetUsersAsync();
        }
        catch
        {
            return [];
        }
    }
}
