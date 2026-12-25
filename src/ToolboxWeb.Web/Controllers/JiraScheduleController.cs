using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Schedule (/schedule.html, Jira group): the person's subtasks on the days of a week, by due date.
/// The page (Content/js/jira-schedule*.js) plans in the browser; Save writes the dates it was asked
/// to confirm. New subtasks and work logs go to JiraRequestsController, status changes to
/// JiraWorkflowController.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraScheduleController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraScheduleService _schedule;
    private readonly IJiraWorklogService _worklogs;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;

    public JiraScheduleController(
        IJiraAuthService jiraAuth,
        IJiraScheduleService schedule,
        IJiraWorklogService worklogs,
        ICurrentUserService currentUser,
        IStringLocalizer<SharedResource> localizer,
        AppModeInfo mode,
        IDesktopJiraService desktopJira)
    {
        _jiraAuth = jiraAuth;
        _schedule = schedule;
        _worklogs = worklogs;
        _currentUser = currentUser;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraSchedule)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraSchedule, Name = ToolboxRouteSlugs.RouteNames.JiraScheduleHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return await NoSessionAsync();
        }

        return View(model: session.BaseUrl);
    }

    [HttpGet("/JiraSchedule/Data")]
    public Task<IActionResult> Data() =>
        ReadAsync(true, "JiraRequests.LoadFailed", async (session, ct) => await _schedule.GetAsync(session, ct));

    /// <summary>
    /// What was really logged in the weeks that can be opened, and how far back time can still be
    /// logged. keys: one issue per project. Read after the board, which does not wait for it.
    /// </summary>
    [HttpGet("/JiraSchedule/Past")]
    public Task<IActionResult> Past([FromQuery] string? keys)
    {
        var list = (keys ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return ReadAsync(
            list.Count <= JiraRequestService.MaxKeys && list.All(JiraWorkService.IsValidKey),
            "JiraSchedule.Note.PastUnread",
            async (session, ct) => await _worklogs.GetPastAsync(session, JiraScheduleService.FirstDay(AppClock.Today), list, ct));
    }

    /// <summary>Writes the dates and estimates the person confirmed; answers with one result per issue.</summary>
    [HttpPost("/JiraSchedule/Save")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Save([FromBody] JiraScheduleSaveRequest? request) =>
        ReadAsync(
            JiraScheduleService.IsValid(request),
            "Jira.Save.Failed",
            async (session, _) => await _schedule.SaveAsync(session, _currentUser.UserId, request!.Changes));

    private async Task<IActionResult> ReadAsync(bool valid, string failedKey, Func<JiraSession, CancellationToken, Task<object>> read)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!valid)
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await read(session, HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer[failedKey].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value,
                withJiraMessages: true)));
        }
    }

    // Same answers as the other Jira screens: a desktop goes to Settings, the other copies to the Jira sign-in.
    private async Task<IActionResult> NoSessionAsync()
    {
        var returnUrl = $"{Request.Path}{Request.QueryString}";
        if (_mode.IsDesktop)
        {
            var status = _desktopJira.GetStatus();
            if (status.Configured)
            {
                TempData[TempDataKeys.ErrorMessage] = status.LastError ?? _localizer["Settings.Jira.Unreachable"].Value;
            }
            else
            {
                TempData[TempDataKeys.InfoMessage] = _localizer["Settings.Jira.Required"].Value;
            }

            return RedirectToRoute(ToolboxRouteSlugs.RouteNames.SettingsHtml, new { returnUrl });
        }

        await _jiraAuth.SignOutAsync(HttpContext);
        TempData[TempDataKeys.ErrorMessage] = _localizer["Jira.SessionExpired"].Value;
        return RedirectToPage("/Account/Login", new { area = "Identity", returnUrl });
    }
}
