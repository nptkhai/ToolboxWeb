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
/// Workflow (/workflow.html, Jira group): issues by the workflow they follow, read from the
/// Workflow catalog. The page (Content/js/jira-workflow.js) builds one query per workflow tab and
/// asks only for the open tab (POST Search; JQL can hold hundreds of project keys), counts the
/// others (POST Count), and reads an issue's text and comments when it is opened (GET Issue).
/// The searches are POSTs that change nothing, so an ended desktop license still allows them.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraWorkflowController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraWorkService _work;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;
    private readonly IJiraTransitionService _transitions;
    private readonly ICurrentUserService _currentUser;

    public JiraWorkflowController(
        IJiraAuthService jiraAuth,
        IJiraWorkService work,
        IStringLocalizer<SharedResource> localizer,
        AppModeInfo mode,
        IDesktopJiraService desktopJira,
        IJiraTransitionService transitions,
        ICurrentUserService currentUser)
    {
        _transitions = transitions;
        _currentUser = currentUser;
        _jiraAuth = jiraAuth;
        _work = work;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraWorkflow)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraWorkflow, Name = ToolboxRouteSlugs.RouteNames.JiraWorkflowHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return await NoSessionAsync();
        }

        return View(model: session.BaseUrl);
    }

    [HttpPost("/JiraWorkflow/Search")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Search([FromBody] JiraWorkSearchRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!JiraWorkService.IsValidJql(request?.Jql))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await _work.SearchAsync(session, request!.Jql!, cancellationToken: HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(Message(ex, "Jira.SearchFailed")));
        }
    }

    [HttpPost("/JiraWorkflow/Count")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Count([FromBody] JiraWorkCountRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request?.Jqls is not { Count: > 0 and <= JiraWorkService.MaxCounts } jqls || !jqls.All(JiraWorkService.IsValidJql))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        return Json(JiraApiResponse<object>.Ok(await _work.CountAsync(session, jqls, HttpContext.RequestAborted)));
    }

    [HttpGet("/JiraWorkflow/Issue")]
    public async Task<IActionResult> Issue([FromQuery] string? key)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!JiraWorkService.IsValidKey(key))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await _work.GetIssueAsync(session, key!, HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(Message(ex, "JiraWorkflow.IssueFailed")));
        }
    }

    /// <summary>The parents of subtasks that are about to be finished, with their subtask counts. A POST that changes nothing.</summary>
    [HttpPost("/JiraWorkflow/Parents")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Parents([FromBody] JiraParentsRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request?.Keys is not { Count: > 0 and <= JiraTransitionService.MaxIssues } keys || !keys.All(JiraWorkService.IsValidKey))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await _work.GetParentsAsync(session, keys, HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(Message(ex, "JiraWorkflow.Parent.Failed")));
        }
    }

    /// <summary>The steps Jira offers for an issue now (issues whose workflow the catalog does not know).</summary>
    [HttpGet("/JiraWorkflow/Transitions")]
    public async Task<IActionResult> Transitions([FromQuery] string? key)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!JiraWorkService.IsValidKey(key))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await _transitions.GetOptionsAsync(session, key!, HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(Message(ex, "JiraWorkflow.Move.Failed")));
        }
    }

    /// <summary>Before the confirmation: still in the status the page saw, and is the first step offered now? Writes nothing.</summary>
    [HttpPost("/JiraWorkflow/Check")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Check([FromBody] JiraTransitionRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!JiraTransitionService.IsValid(request))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await _transitions.CheckAsync(session, request!, HttpContext.RequestAborted)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(Message(ex, "JiraWorkflow.Move.Failed")));
        }
    }

    /// <summary>Writes status changes to Jira after the person confirmed them; one result per issue.</summary>
    [HttpPost("/JiraWorkflow/Transition")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Transition([FromBody] JiraTransitionRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (!JiraTransitionService.IsValid(request))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        return Json(JiraApiResponse<object>.Ok(await _transitions.RunAsync(session, _currentUser.UserId, request!, HttpContext.RequestAborted)));
    }

    private string Message(Exception ex, string fallbackKey) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer[fallbackKey].Value,
        _localizer["Jira.SessionExpired"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["Jira.InvalidRequest"].Value,
        withJiraMessages: true);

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
