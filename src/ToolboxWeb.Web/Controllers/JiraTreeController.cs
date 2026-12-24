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
/// Project tree (/project-tree.html, Jira group): a project's epics, issues and subtasks as one tree,
/// a branch in full beside it, and new issues created right in the picked branch. The page is
/// Content/js/jira-tree.js; new subtasks and work logs go to JiraRequestsController, status changes
/// to JiraWorkflowController.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraTreeController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraTreeService _tree;
    private readonly IJiraIssueCreateService _issues;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;

    public JiraTreeController(
        IJiraAuthService jiraAuth,
        IJiraTreeService tree,
        IJiraIssueCreateService issues,
        ICurrentUserService currentUser,
        IStringLocalizer<SharedResource> localizer,
        AppModeInfo mode,
        IDesktopJiraService desktopJira)
    {
        _jiraAuth = jiraAuth;
        _tree = tree;
        _issues = issues;
        _currentUser = currentUser;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraTree)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraTree, Name = ToolboxRouteSlugs.RouteNames.JiraTreeHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return await NoSessionAsync();
        }

        return View(model: session.BaseUrl);
    }

    /// <summary>Everything in a project but its subtasks.</summary>
    [HttpGet("/JiraTree/Issues")]
    public Task<IActionResult> Issues([FromQuery] string? project) =>
        ReadAsync(
            JiraWorkService.IsValidKey(project),
            "JiraTree.LoadFailed",
            async (session, ct) => await _tree.GetIssuesAsync(session, project!, ct));

    [HttpGet("/JiraTree/Subtasks")]
    public Task<IActionResult> Subtasks([FromQuery] string? project) =>
        ReadAsync(
            JiraWorkService.IsValidKey(project),
            "JiraTree.SubtasksFailed",
            async (session, ct) => await _tree.GetSubtasksAsync(session, project!, ct));

    [HttpGet("/JiraTree/Branch")]
    public Task<IActionResult> Branch([FromQuery] string? key) =>
        ReadAsync(
            JiraWorkService.IsValidKey(key),
            "JiraTree.BranchFailed",
            async (session, ct) => await _tree.GetBranchAsync(session, key!, ct));

    /// <summary>Who has the issues of the branch table, and their hours. A POST that changes nothing: the keys do not fit an address.</summary>
    [HttpPost("/JiraTree/Rows")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Rows([FromBody] JiraTreeRowsRequest? request) =>
        ReadAsync(
            request?.Keys is { Count: > 0 and <= JiraTreeService.MaxRows } keys && keys.All(JiraWorkService.IsValidKey),
            "JiraTree.BranchFailed",
            async (session, ct) => await _tree.GetRowsAsync(session, request!.Keys, ct));

    /// <summary>What can be created in a project; with full, also what the "new issue" dialog needs. Writes nothing.</summary>
    [HttpGet("/JiraTree/IssueForm")]
    public Task<IActionResult> IssueForm([FromQuery] string? project, [FromQuery] string? epic, [FromQuery] bool full) =>
        ReadAsync(
            JiraWorkService.IsValidKey(project) && (string.IsNullOrEmpty(epic) || JiraWorkService.IsValidKey(epic)),
            "JiraTree.Create.FormFailed",
            async (session, ct) => await _issues.GetFormAsync(session, project!, epic, full, ct));

    /// <summary>Creates one issue after the person confirmed the dialog, or looks for the one an unanswered try may have made.</summary>
    [HttpPost("/JiraTree/Issue")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Issue([FromBody] JiraIssueRequest? request) =>
        ReadAsync(
            JiraIssueCreateService.IsValid(request),
            "JiraTree.Create.Failed",
            async (session, _) => await _issues.CreateAsync(session, _currentUser.UserId, request!));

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
