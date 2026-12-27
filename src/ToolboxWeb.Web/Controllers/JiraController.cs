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
    private readonly IJiraAuthService _jiraAuth;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;
    private readonly IJiraCatalogService _catalogs;
    private readonly IJiraStatisticsService _statistics;
    private readonly JiraStatSyncRuns _syncRuns;

    public JiraController(
        IJiraAuthService jiraAuth,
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
}
