using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Ai.Mcp;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// AI connections (the "AI connections" tab of Catalogs, Views/JiraCatalog/_AiConnections.cshtml)
/// and requests to them. Every change answers with the whole state, which the page draws again.
/// Nothing here carries [AllowWhenUnlicensed]: an ended desktop license stops AI too.
/// </summary>
[NotInWebMode]
[Authorize]
[AiAccessRequired]
[AutoValidateAntiforgeryToken]
public class AiController(IAiConnectionService connections, IAiTaskService tasks, IMcpAccessService mcp, AiAccess aiAccess, IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/Ai/State")]
    public Task<IActionResult> State() => AnswerAsync(StateAsync);

    [HttpPost("/Ai/Enabled")]
    public Task<IActionResult> Enabled([FromBody] AiEnableRequest? request) =>
        ChangeAsync(request, x => connections.SetEnabledAsync(x.Enabled, HttpContext.RequestAborted));

    [HttpPost("/Ai/Rules")]
    public Task<IActionResult> Rules([FromBody] AiRules? request) =>
        ChangeAsync(request, x => connections.ChangeRulesAsync(x, HttpContext.RequestAborted));

    /// <summary>Looks for the agent CLIs again. Apart from the state: starting them takes a few seconds.</summary>
    [AiLocalOnly]
    [HttpGet("/Ai/Programs")]
    public Task<IActionResult> Programs() =>
        AnswerAsync(async () => await connections.GetProgramsAsync(HttpContext.RequestAborted));

    /// <summary>Opens Windows' folder dialog for the source folder.</summary>
    [AiLocalOnly]
    [HttpPost("/Ai/PickSourceFolder")]
    public Task<IActionResult> PickSourceFolder([FromBody] AiFolderRequest? request) =>
        AnswerAsync(async () => new { path = await connections.PickSourceFolderAsync(request?.Path) });

    [HttpPost("/Ai/Connection")]
    public Task<IActionResult> Connection([FromBody] AiConnectionInput? request) =>
        AnswerAsync(async () =>
        {
            var id = await connections.SaveAsync(NeedSafeKey(request), HttpContext.RequestAborted);
            return new { id, state = await StateAsync() };
        });

    /// <summary>Tries the form's values without saving them.</summary>
    [HttpPost("/Ai/Try")]
    public Task<IActionResult> Try([FromBody] AiConnectionInput? request) =>
        AnswerAsync(async () => await connections.TryAsync(NeedSafeKey(request), HttpContext.RequestAborted));

    [HttpPost("/Ai/Check")]
    public Task<IActionResult> Check([FromBody] AiIdRequest? request) =>
        AnswerAsync(async () =>
        {
            var result = await connections.CheckAsync(Need(request).Id, HttpContext.RequestAborted);
            return new { ok = result.Ok, message = result.Message, state = await StateAsync() };
        });

    [HttpPost("/Ai/ConnectionEnabled")]
    public Task<IActionResult> ConnectionEnabled([FromBody] AiEnableRequest? request) =>
        ChangeAsync(request, x => connections.SetConnectionEnabledAsync(x.Id, x.Enabled, HttpContext.RequestAborted));

    [HttpPost("/Ai/Order")]
    public Task<IActionResult> Order([FromBody] AiOrderRequest? request) =>
        ChangeAsync(request, x => connections.ReorderAsync(x.Ids ?? [], HttpContext.RequestAborted));

    [HttpPost("/Ai/Delete")]
    public Task<IActionResult> Delete([FromBody] AiIdRequest? request) =>
        ChangeAsync(request, x => connections.DeleteAsync(x.Id, HttpContext.RequestAborted));

    /// <summary>"Try it": masks the typed text and shows what would be sent. Sends nothing.</summary>
    [HttpPost("/Ai/Trial")]
    public Task<IActionResult> Trial([FromBody] AiTrialRequest? request) =>
        AnswerAsync(async () =>
        {
            var trial = Need(request);
            var draft = new AiDraft(AiFeatures.Trial, localizer["Ai.Trial.Instructions"].Value, trial.Text ?? string.Empty);
            return await tasks.PrepareAsync(draft, trial.ConnectionId, HttpContext.RequestAborted);
        });

    /// <summary>Sends a preview the person has seen. Closing the request (Cancel) stops it.</summary>
    [HttpPost("/Ai/Run")]
    public Task<IActionResult> Run([FromBody] AiRunRequest? request) =>
        AnswerAsync(async () =>
        {
            var run = Need(request);
            return await tasks.RunAsync(run.PreviewId, run.ConnectionId, HttpContext.RequestAborted);
        });

    // Which AI apps may ask Jira through Toolkit (McpController answers them).

    [AiLocalOnly]
    [HttpGet("/Ai/Mcp")]
    public Task<IActionResult> Mcp() => AnswerAsync(McpStateAsync);

    [AiLocalOnly]
    [HttpPost("/Ai/McpEnabled")]
    public Task<IActionResult> McpEnabled([FromBody] AiEnableRequest? request) =>
        AnswerAsync(async () =>
        {
            await mcp.SetEnabledAsync(Need(request).Enabled, HttpContext.RequestAborted);
            return await McpStateAsync();
        });

    [AiLocalOnly]
    [HttpPost("/Ai/McpTool")]
    public Task<IActionResult> McpTool([FromBody] McpToolRequest? request) =>
        AnswerAsync(async () =>
        {
            await mcp.SetToolAsync(Need(request).Name, request!.Enabled, HttpContext.RequestAborted);
            return await McpStateAsync();
        });

    /// <summary>The only answer that carries a token: the configuration to copy, shown once.</summary>
    [AiLocalOnly]
    [HttpPost("/Ai/McpClient")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> McpClient([FromBody] McpClientInput? request) =>
        AnswerAsync(async () =>
        {
            var setup = await mcp.AddClientAsync(Need(request), $"{Request.Scheme}://{Request.Host}{McpEndpoint.Path}", HttpContext.RequestAborted);
            return new { setup, state = await McpStateAsync() };
        });

    [AiLocalOnly]
    [HttpPost("/Ai/McpDelete")]
    public Task<IActionResult> McpDelete([FromBody] AiIdRequest? request) =>
        AnswerAsync(async () =>
        {
            await mcp.DeleteClientAsync(Need(request).Id, HttpContext.RequestAborted);
            return await McpStateAsync();
        });

    private async Task<object> McpStateAsync() => await mcp.GetStateAsync(HttpContext.RequestAborted);

    private async Task<object> StateAsync() => await connections.GetStateAsync(HttpContext.RequestAborted);

    private Task<IActionResult> ChangeAsync<T>(T? request, Func<T, Task> change) where T : class =>
        AnswerAsync(async () =>
        {
            await change(Need(request));
            return await StateAsync();
        });

    // The key has already crossed the network when this says no, so the page does not offer the form either.
    private AiConnectionInput NeedSafeKey(AiConnectionInput? request) =>
        string.IsNullOrWhiteSpace(Need(request).Secret) || aiAccess.CanTakeKey(HttpContext) ? request! : throw new AiUserException(localizer["Ai.Validation.Https"].Value);

    private T Need<T>(T? request) where T : class =>
        request ?? throw new AiUserException(localizer["Ai.InvalidRequest"].Value);

    private async Task<IActionResult> AnswerAsync(Func<Task<object>> work)
    {
        try
        {
            return Json(JiraApiResponse<object>.Ok(await work()));
        }
        catch (AiUserException ex)
        {
            return Json(JiraApiResponse<object>.Fail(ex.Message));
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The page has gone or the person pressed Cancel: nobody reads this answer.
            return new EmptyResult();
        }
    }
}
