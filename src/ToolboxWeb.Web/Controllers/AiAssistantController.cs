using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Jira assistant (/assistant.html, Jira group): questions about Jira answered by the person's own
/// AI connection (docs/AI_PLAN.md, stage 5). Only where AiAccess allows AI. Nothing here writes to Jira.
/// </summary>
[NotInWebMode]
[Authorize(Policy = "JiraOnly")]
[AiAccessRequired]
[AutoValidateAntiforgeryToken]
public class AiAssistantController(
    IAiAssistantService assistant,
    IAiConnectionService connections,
    IJiraAuthService jiraAuth,
    IDesktopJiraService desktopJira,
    AppModeInfo mode,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/" + ToolboxRouteSlugs.Pages.Assistant)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.Assistant, Name = ToolboxRouteSlugs.RouteNames.AssistantHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return await NoSessionAsync();
        }

        var rules = await connections.GetRulesAsync(HttpContext.RequestAborted);
        var connection = AiConnectionService.ConnectionFor(AiFeatures.Assistant, rules, await connections.GetEnabledAsync(HttpContext.RequestAborted));
        return View(new AiAssistantPage(session.BaseUrl, rules.Enabled && connection is not null, rules.AssistantAuto));
    }

    [HttpPost("/Ai/Assistant/Ask")]
    public Task<IActionResult> Ask([FromBody] AiAssistantAskRequest? request) =>
        AnswerAsync(async _ => await assistant.AskAsync(request?.ConversationId, request?.Question, HttpContext.RequestAborted));

    /// <summary>Sends the step that was shown. Closing the request (Stop) stops it.</summary>
    [HttpPost("/Ai/Assistant/Send")]
    public Task<IActionResult> Send([FromBody] AiAssistantSendRequest? request) =>
        AnswerAsync(async session => await assistant.SendAsync(session, request ?? new AiAssistantSendRequest(), HttpContext.RequestAborted));

    [HttpPost("/Ai/Assistant/End")]
    public Task<IActionResult> End([FromBody] AiAssistantSendRequest? request) =>
        AnswerAsync(_ =>
        {
            assistant.End(request?.ConversationId);
            return Task.FromResult<object>(true);
        });

    [HttpPost("/Ai/Assistant/Auto")]
    public Task<IActionResult> Auto([FromBody] AiEnableRequest? request) =>
        AnswerAsync(async _ =>
        {
            await assistant.SetAutoAsync(request?.Enabled == true, HttpContext.RequestAborted);
            return true;
        });

    private async Task<IActionResult> AnswerAsync(Func<JiraSession, Task<object>> work)
    {
        var session = await jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(localizer["Jira.SessionExpired"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await work(session)));
        }
        catch (AiUserException ex)
        {
            return Json(JiraApiResponse<object>.Fail(ex.Message));
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new EmptyResult();
        }
    }

    // Same answers as the other Jira screens.
    private async Task<IActionResult> NoSessionAsync()
    {
        var returnUrl = $"{Request.Path}{Request.QueryString}";
        if (mode.IsDesktop)
        {
            var status = desktopJira.GetStatus();
            TempData[status.Configured ? TempDataKeys.ErrorMessage : TempDataKeys.InfoMessage] = status.Configured
                ? status.LastError ?? localizer["Settings.Jira.Unreachable"].Value
                : localizer["Settings.Jira.Required"].Value;
            return RedirectToRoute(ToolboxRouteSlugs.RouteNames.SettingsHtml, new { returnUrl });
        }

        await jiraAuth.SignOutAsync(HttpContext);
        TempData[TempDataKeys.ErrorMessage] = localizer["Jira.SessionExpired"].Value;
        return RedirectToPage("/Account/Login", new { area = "Identity", returnUrl });
    }
}
