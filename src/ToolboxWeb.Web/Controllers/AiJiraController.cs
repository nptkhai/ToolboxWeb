using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// What the Jira screens prepare for an AI service (Content/js/ai-assist.js, Services/Ai/AiJiraService.cs).
/// Every action only reads Jira and answers with a preview; sending it is POST /Ai/Run (AiController).
/// </summary>
[NotInWebMode]
[Authorize(Policy = "JiraOnly")]
[AiAccessRequired]
[AutoValidateAntiforgeryToken]
public class AiJiraController(IAiJiraService ai, IJiraAuthService jiraAuth, IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpPost("/Ai/Jira/Estimate")]
    public Task<IActionResult> Estimate([FromBody] AiIssueRequest? request) =>
        AnswerAsync(JiraWorkService.IsValidKey(request?.Key), async (session, ct) => await ai.PrepareEstimateAsync(session, request!.Key!, request.Title, ct));

    [HttpPost("/Ai/Jira/Summary")]
    public Task<IActionResult> Summary([FromBody] AiIssueRequest? request) =>
        AnswerAsync(JiraWorkService.IsValidKey(request?.Key), async (session, ct) => await ai.PrepareSummaryAsync(session, request!.Key!, ct));

    [HttpPost("/Ai/Jira/Worklog")]
    public Task<IActionResult> Worklog([FromBody] AiWorklogRequest? request) =>
        AnswerAsync(JiraWorkService.IsValidKey(request?.Key), async (session, ct) => await ai.PrepareWorklogAsync(session, request!, ct));

    /// <summary>The previews of the estimate check: up to 20 finished subtasks.</summary>
    [HttpPost("/Ai/Jira/Trial")]
    public Task<IActionResult> Trial() =>
        AnswerAsync(true, async (session, ct) => await ai.PrepareTrialAsync(session, ct));

    [HttpPost("/Ai/Jira/TrialResult")]
    public Task<IActionResult> TrialResult([FromBody] AiOrderRequest? request) =>
        AnswerAsync(request?.Ids is { Count: > 0 and <= AiJiraRules.TrialSize }, async (session, ct) => await ai.FinishTrialAsync(session, request!.Ids, ct));

    [HttpPost("/Ai/Jira/Used")]
    public Task<IActionResult> Used([FromBody] AiUsedRequest? request) =>
        AnswerAsync(request is not null, async (session, ct) =>
        {
            await ai.KeepUsedAsync(session, request!.RunId, request.Estimate, ct);
            return true;
        });

    private async Task<IActionResult> AnswerAsync(bool valid, Func<JiraSession, CancellationToken, Task<object>> work)
    {
        var session = await jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return Json(JiraApiResponse<object>.LoginRequired(localizer["Jira.SessionExpired"].Value));
        }

        if (!valid)
        {
            return Json(JiraApiResponse<object>.Fail(localizer["Jira.InvalidRequest"].Value));
        }

        try
        {
            return Json(JiraApiResponse<object>.Ok(await work(session, HttpContext.RequestAborted)));
        }
        catch (AiUserException ex)
        {
            return Json(JiraApiResponse<object>.Fail(ex.Message));
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                localizer["Ai.JiraFailed"].Value,
                localizer["Jira.SessionExpired"].Value,
                localizer["Jira.NotFound"].Value,
                localizer["Jira.InvalidRequest"].Value)));
        }
    }
}
