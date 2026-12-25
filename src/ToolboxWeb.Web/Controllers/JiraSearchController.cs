using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Issue search (/search.html, Jira group; opened from Task management and Ctrl+K). The page
/// (Content/js/jira-search.js) asks Jira only when a search is run. Work logs go to
/// JiraRequestsController, status changes to JiraWorkflowController.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraSearchController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraSearchService _search;
    private readonly IStringLocalizer<SharedResource> _localizer;

    public JiraSearchController(IJiraAuthService jiraAuth, IJiraSearchService search, IStringLocalizer<SharedResource> localizer)
    {
        _jiraAuth = jiraAuth;
        _search = search;
        _localizer = localizer;
    }

    // The page itself (GET /search.html) is still the earlier one, JiraController.SearchPage: this
    // controller takes the address over once Views/JiraSearch is written.

    /// <summary>Runs one search. Changes nothing, so it also works on an ended desktop license.</summary>
    [HttpPost("/JiraSearch/Run")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Run([FromBody] JiraIssueSearchRequest? request)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(_localizer["Jira.SessionExpired"].Value));
        }

        if (request is null || (request.Advanced && request.Jql?.Length > JiraWorkService.MaxJqlLength))
        {
            return Json(JiraApiResponse<object>.Fail(_localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            var result = await _search.SearchAsync(session, request, HttpContext.RequestAborted);
            return Json(result is null
                ? JiraApiResponse<object>.Fail(_localizer["JiraSearch.NothingAsked"].Value)
                : JiraApiResponse<object>.Ok(result));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["JiraSearch.Failed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value,
                withJiraMessages: true)));
        }
    }
}
