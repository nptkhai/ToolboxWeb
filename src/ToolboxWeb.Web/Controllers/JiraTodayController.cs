using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Task management (/tasks.html, Jira group): what to do today. The page (Content/js/jira-today.js)
/// shows the last sync, kept in the browser; only its "Sync" button reads Jira, through the
/// endpoints of the Requests and Schedule screens. Nothing is read when the page opens.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraTodayController : Controller
{
    private readonly IJiraAuthService _jiraAuth;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly AppModeInfo _mode;
    private readonly IDesktopJiraService _desktopJira;

    public JiraTodayController(IJiraAuthService jiraAuth, IStringLocalizer<SharedResource> localizer, AppModeInfo mode, IDesktopJiraService desktopJira)
    {
        _jiraAuth = jiraAuth;
        _localizer = localizer;
        _mode = mode;
        _desktopJira = desktopJira;
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.JiraWorklist)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.JiraWorklist, Name = ToolboxRouteSlugs.RouteNames.JiraWorklistHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        return session is null ? await NoSessionAsync() : View(model: session.BaseUrl);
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
