using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Requests (/requests.html, Jira group): the person's subtasks by where they are in their life,
/// from a parent nobody picked up to one that came back after testing. The page
/// (Content/js/jira-requests.js) puts the issues in tabs with Content/js/jira-request-rules.js;
/// an issue's text and comments come from GET /JiraWorkflow/Issue. It writes new subtasks and work logs;
/// status changes go to JiraWorkflowController.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraRequestsController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraRequestService _requests;
    private readonly IJiraSubtaskService _subtasks;
    private readonly IJiraWorklogService _worklogs;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;

    public JiraRequestsController(
        IJiraAuthService jiraAuth,
        IJiraRequestService requests,
        IJiraSubtaskService subtasks,
        IJiraWorklogService worklogs,
        ICurrentUserService currentUser,
        IStringLocalizer<SharedResource> localizer,
        AppModeInfo mode,
        IDesktopJiraService desktopJira)
    {
        _jiraAuth = jiraAuth;
        _requests = requests;
        _subtasks = subtasks;
        _worklogs = worklogs;
        _currentUser = currentUser;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraRequests)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraRequests, Name = ToolboxRouteSlugs.RouteNames.JiraRequestsHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return await NoSessionAsync();
        }

        return View(model: session.BaseUrl);
    }

    [HttpGet("/JiraRequests/Data")]
    public Task<IActionResult> Data([FromQuery] int days) =>
        ReadAsync(
            JiraRequestService.DayChoices.Contains(days),
            "JiraRequests.LoadFailed",
            async (session, ct) => await _requests.GetAsync(session, days, finished: true, ct));

    /// <summary>Status changes of up to 100 issues. A POST that changes nothing: the keys do not fit an address.</summary>
    [HttpPost("/JiraRequests/History")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public Task<IActionResult> History([FromBody] JiraRequestHistoryRequest? request) =>
        ReadAsync(
            request?.Keys is { Count: > 0 and <= JiraRequestService.MaxKeys } keys && keys.All(JiraWorkService.IsValidKey),
            "JiraRequests.HistoryFailed",
            async (session, ct) => await _requests.GetHistoryAsync(session, request!.Keys, ct));

    /// <summary>How many comments and files up to 100 issues have. Read after the list is shown: Jira is slow at it. A POST that changes nothing.</summary>
    [HttpPost("/JiraRequests/Marks")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Marks([FromBody] JiraRequestHistoryRequest? request) =>
        ReadAsync(
            request?.Keys is { Count: > 0 and <= JiraRequestService.MaxKeys } keys && keys.All(JiraWorkService.IsValidKey),
            "JiraRequests.LoadFailed",
            async (session, ct) => await _requests.GetMarksAsync(session, request!.Keys, ct));

    [HttpGet("/JiraRequests/Siblings")]
    public Task<IActionResult> Siblings([FromQuery] string? key) =>
        ReadAsync(
            JiraWorkService.IsValidKey(key),
            "JiraRequests.LoadFailed",
            async (session, ct) => await _requests.GetSiblingsAsync(session, key!, ct));

    [HttpGet("/JiraRequests/Timeline")]
    public Task<IActionResult> Timeline([FromQuery] string? key) =>
        ReadAsync(
            JiraWorkService.IsValidKey(key),
            "JiraRequests.HistoryFailed",
            async (session, ct) => await _requests.GetTimelineAsync(session, key!, ct));

    /// <summary>What the "new subtask" dialog shows for a parent. Writes nothing.</summary>
    [HttpGet("/JiraRequests/SubtaskForm")]
    public Task<IActionResult> SubtaskForm([FromQuery] string? key) =>
        ReadAsync(
            JiraWorkService.IsValidKey(key),
            "JiraRequests.Create.FormFailed",
            async (session, ct) => await _subtasks.GetFormAsync(session, key!, ct));

    /// <summary>Creates one subtask after the person confirmed the dialog, or looks for the one an unanswered try may have made.</summary>
    [HttpPost("/JiraRequests/Subtask")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Subtask([FromBody] JiraSubtaskRequest? request) =>
        ReadAsync(
            JiraSubtaskService.IsValid(request),
            "JiraRequests.Create.Failed",
            async (session, _) => await _subtasks.CreateAsync(session, _currentUser.UserId, request!));

    /// <summary>What the log dialog shows for the picked subtasks. Writes nothing.</summary>
    [HttpGet("/JiraRequests/LogForm")]
    public Task<IActionResult> LogForm([FromQuery] string? keys)
    {
        var list = (keys ?? string.Empty).Split(',').Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return ReadAsync(
            list.Count <= JiraWorklogService.MaxIssues && list.All(JiraWorkService.IsValidKey),
            "JiraRequests.Log.FormFailed",
            async (session, ct) => await _worklogs.GetFormAsync(session, list, ct));
    }

    /// <summary>The person's logs of one day.</summary>
    [HttpGet("/JiraRequests/LogDay")]
    public Task<IActionResult> LogDay([FromQuery] string? date)
    {
        var valid = DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
        return ReadAsync(valid, "JiraRequests.Log.DayFailed", async (session, ct) => await _worklogs.GetDayAsync(session, day, ct));
    }

    /// <summary>Logs time on one subtask after the person confirmed the dialog, or looks for the log an unanswered try may have made.</summary>
    [HttpPost("/JiraRequests/Worklog")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Worklog([FromBody] JiraLogRequest? request) =>
        ReadAsync(
            JiraWorklogService.IsValid(request),
            "JiraRequests.Log.Failed",
            async (session, _) => await _worklogs.LogAsync(session, _currentUser.UserId, request!));

    /// <summary>Takes back a log the dialog has just written, after the person confirmed it there.</summary>
    [HttpPost("/JiraRequests/DeleteWorklog")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteWorklog([FromBody] JiraLogDeleteRequest? request) =>
        ReadAsync(
            JiraWorklogService.IsValid(request),
            "JiraRequests.Log.DeleteFailed",
            async (session, _) => await _worklogs.DeleteAsync(session, _currentUser.UserId, request!));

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
