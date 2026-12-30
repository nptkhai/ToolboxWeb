using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// AI work (/ai-work.html, Jira group; docs/AI_WORK_PLAN.md): the issues an AI agent works on, read
/// from the workflow's files in the person's workspace. Desktop only, like everything that uses the
/// files and programs of this computer. It writes the person's answers and test results into those
/// files (stage 1b), each write asked for on the screen; everything else only reads.
/// </summary>
[Authorize]
[NotInWebMode]
[AiLocalOnly]
[AutoValidateAntiforgeryToken]
public class AgentWorkController(
    IAgentWorkService work,
    IAgentIssueService issues,
    IAgentSessionService sessions,
    IAgentRunService runs,
    IAgentBranchService branches,
    IAgentCompareService compare,
    AgentRunWorker worker,
    IJiraAuthService jiraAuth,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/" + ToolboxRouteSlugs.Pages.AgentWork)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.AgentWork, Name = ToolboxRouteSlugs.RouteNames.AgentWorkHtml)]
    public async Task<IActionResult> Index()
    {
        var session = await jiraAuth.GetCurrentSessionAsync(HttpContext);
        return View(new AgentWorkPage(await work.GetWorkspaceAsync(HttpContext.RequestAborted), session?.BaseUrl, OperatingSystem.IsWindows()));
    }

    [HttpPost("/AgentWork/PickFolder")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> PickFolder([FromBody] AgentWorkFolderRequest? request) => AnswerAsync(async () => new { path = await work.PickFolderAsync(request?.Path) });

    [HttpPost("/AgentWork/Check")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Check([FromBody] AgentWorkFolderRequest? request) => AnswerAsync(() => Task.FromResult<object>(work.Check(request?.Path)));

    [HttpPost("/AgentWork/Folder")]
    public Task<IActionResult> Folder([FromBody] AgentWorkFolderRequest? request) => AnswerAsync(async () => await work.SaveWorkspaceAsync(request?.Path, HttpContext.RequestAborted));

    /// <summary>The files a work folder lacks, to look at before they are made.</summary>
    [HttpPost("/AgentWork/Missing")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Missing([FromBody] AgentWorkFolderRequest? request) => AnswerAsync(() => Task.FromResult<object>(work.GetMissing(request?.Path)));

    [HttpPost("/AgentWork/Create")]
    public Task<IActionResult> Create([FromBody] AgentWorkCreateRequest? request) => AnswerAsync(() => Task.FromResult<object>(work.CreateMissing(request)), "AgentWork.Error.Create");

    /// <summary>The workflows side by side.</summary>
    [HttpGet("/AgentWork/Compare")]
    public Task<IActionResult> Compare([FromQuery] string? period) => AnswerAsync(async () => await compare.GetAsync(period, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/List")]
    public Task<IActionResult> List([FromQuery] string? stamp) => AnswerAsync(async () => await work.ListAsync(stamp, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/Issue")]
    public Task<IActionResult> Issue([FromQuery] string? key) => AnswerAsync(async () => await work.GetAsync(key, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/File")]
    public Task<IActionResult> Text([FromQuery] string? key, [FromQuery] string? name) => AnswerAsync(async () => await work.ReadFileAsync(key, name, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/Changes")]
    public Task<IActionResult> Changes([FromQuery] string? key) => AnswerAsync(async () => await work.GetChangesAsync(key, HttpContext.RequestAborted));

    /// <summary>What the AI sessions do now. Asked every few seconds; the sessions come only when something happened.</summary>
    [HttpGet("/AgentWork/Live")]
    public Task<IActionResult> Live([FromQuery] string? version) => AnswerAsync(async () =>
    {
        var live = await sessions.GetLiveAsync(version, HttpContext.RequestAborted);
        return live.Sessions is null ? live : live with { Runs = await runs.GetRunsAsync(HttpContext.RequestAborted), Paused = worker.Paused, Targets = await issues.GetTargetsAsync(HttpContext.RequestAborted) };
    });

    /// <summary>Whether runs can be started here, and with what.</summary>
    [HttpGet("/AgentWork/Runner")]
    public Task<IActionResult> Runner() => AnswerAsync(async () => await runs.GetRunnerAsync(HttpContext.RequestAborted));

    /// <summary>How many issues at once, and which repositories get a copy per issue.</summary>
    [HttpPost("/AgentWork/Settings")]
    public Task<IActionResult> Settings([FromBody] AgentWorkSettingsRequest? request) => AnswerAsync(async () => await runs.SaveSettingsAsync(request, HttpContext.RequestAborted));

    /// <summary>The issue's own copies of repositories.</summary>
    [HttpGet("/AgentWork/Branches")]
    public Task<IActionResult> Branches([FromQuery] string? key) => FromGitAsync(async () => await branches.GetAsync(key, HttpContext.RequestAborted));

    /// <summary>Brings the changes of the copies to the branch the person is on, staged and not committed; without "apply" it only tries.</summary>
    [HttpPost("/AgentWork/Return")]
    public Task<IActionResult> Return([FromBody] AgentWorkReturnRequest? request) => FromGitAsync(async () => await branches.ReturnAsync(request, HttpContext.RequestAborted));

    [HttpPost("/AgentWork/RemoveBranches")]
    public Task<IActionResult> RemoveBranches([FromBody] AgentWorkRemoveRequest? request) => FromGitAsync(async () => { await branches.RemoveAsync(request, HttpContext.RequestAborted); return true; });

    [HttpPost("/AgentWork/ShowBranch")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> ShowBranch([FromBody] AgentWorkBranchRequest? request) => FromGitAsync(async () => { await branches.ShowAsync(request?.Key, request?.Repo, HttpContext.RequestAborted); return true; });

    private Task<IActionResult> FromGitAsync(Func<Task<object>> read) => AnswerAsync(async () =>
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is GitWorktreeException or AiException)
        {
            throw new AiUserException(localizer["AgentWork.Error.Git"].Value);
        }
    });

    /// <summary>Puts a step of the workflow into the queue. "4 approve" lets the AI change the approved files.</summary>
    [HttpPost("/AgentWork/Run")]
    public Task<IActionResult> Run([FromBody] AgentWorkRunRequest? request) => AnswerAsync(async () => await runs.StartAsync(request, HttpContext.RequestAborted));

    /// <summary>The person's answer to a question or a permission of the running AI.</summary>
    [HttpPost("/AgentWork/Reply")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Reply([FromBody] AgentWorkReplyRequest? request) => AnswerAsync(() => { runs.Reply(request); return Task.FromResult<object>(true); });

    [HttpPost("/AgentWork/Stop")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Stop([FromBody] AgentWorkRunIdRequest? request) => AnswerAsync(async () => { await runs.StopAsync(request?.Id); return true; });

    [HttpPost("/AgentWork/Resume")]
    public Task<IActionResult> Resume() => AnswerAsync(() => { runs.Resume(); return Task.FromResult<object>(true); });

    [HttpPost("/AgentWork/Backup")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Backup([FromBody] AgentWorkRunIdRequest? request) => AnswerAsync(async () => { await runs.ShowBackupAsync(request?.Id ?? 0, HttpContext.RequestAborted); return true; });

    [HttpGet("/AgentWork/Timeline")]
    public Task<IActionResult> Timeline([FromQuery] string? key) => AnswerAsync(async () => await sessions.GetTimelineAsync(key, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/Hook")]
    public Task<IActionResult> Hook() => AnswerAsync(async () => await work.GetHookAsync(HttpContext.RequestAborted));

    /// <summary>Connects Claude Code or takes the connection away: changes the person's own settings of Claude Code, after they saw what.</summary>
    [HttpPost("/AgentWork/Hook")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Hook([FromBody] AgentWorkHookRequest? request) => AnswerAsync(async () => await work.ChangeHookAsync(request, HttpContext.RequestAborted), "AgentWork.Error.Hook");

    [HttpPost("/AgentWork/Notify")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Notify([FromBody] AgentWorkNotifyRequest? request) => AnswerAsync(async () => await work.SetNotifyAsync(request?.On == true, HttpContext.RequestAborted));

    /// <summary>Writes the person's answers into the decisions of an issue.</summary>
    [HttpPost("/AgentWork/Answers")]
    public Task<IActionResult> Answers([FromBody] AgentWorkAnswersRequest? request) => AnswerAsync(async () => await work.AnswerAsync(request, write: true, HttpContext.RequestAborted), "AgentWork.Error.Write.Busy");

    /// <summary>The lines those answers would change. Writes nothing.</summary>
    [HttpPost("/AgentWork/AnswerLines")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> AnswerLines([FromBody] AgentWorkAnswersRequest? request) => AnswerAsync(async () => await work.AnswerAsync(request, write: false, HttpContext.RequestAborted));

    [HttpPost("/AgentWork/Result")]
    public Task<IActionResult> Result([FromBody] AgentWorkResultRequest? request) => AnswerAsync(async () => await work.SaveResultAsync(request, HttpContext.RequestAborted), "AgentWork.Error.Write.Busy");

    /// <summary>Files of the person for the AI: results of a script it wrote, pictures of what they see.</summary>
    [HttpPost("/AgentWork/Attach")]
    [RequestSizeLimit(AgentWorkService.MaxAttachments * (long)AgentWorkService.MaxAttachment)]
    [RequestFormLimits(MultipartBodyLengthLimit = AgentWorkService.MaxAttachments * (long)AgentWorkService.MaxAttachment)]
    public Task<IActionResult> Attach([FromForm] string? key, [FromForm] List<IFormFile>? files) => AnswerAsync(async () => await work.AttachAsync(key, files ?? [], HttpContext.RequestAborted), "AgentWork.Error.Write.Busy");

    [HttpGet("/AgentWork/Picture")]
    public async Task<IActionResult> Picture([FromQuery] string? key, [FromQuery] string? name)
    {
        try
        {
            var path = await work.PictureAsync(key, name, HttpContext.RequestAborted);
            Response.Headers.XContentTypeOptions = "nosniff";
            return PhysicalFile(path, Path.GetExtension(path).ToLowerInvariant() switch { ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", _ => "image/jpeg" });
        }
        catch (AiUserException)
        {
            return NotFound();
        }
    }

    [HttpPost("/AgentWork/Restore")]
    public Task<IActionResult> Restore([FromBody] AgentWorkRestoreRequest? request) =>
        AnswerAsync(async () =>
        {
            await work.RestoreAsync(request, HttpContext.RequestAborted);
            return true;
        }, "AgentWork.Error.Write.Busy");

    /// <summary>The person's issues, or those of a query, with their subtasks, read when they press Sync. A POST for its many keys; it changes nothing.</summary>
    [HttpPost("/AgentWork/Jira")]
    [AllowWhenUnlicensed]
    public Task<IActionResult> Jira([FromBody] AgentWorkJiraRequest? request) =>
        FromJiraAsync(async session => await issues.ReadAsync(session, request, HttpContext.RequestAborted));

    [HttpGet("/AgentWork/Filters")]
    public Task<IActionResult> Filters() => FromJiraAsync(async session => await issues.GetFiltersAsync(session, HttpContext.RequestAborted));

    /// <summary>What the person chose for their issues, and the prompts to choose from.</summary>
    [HttpGet("/AgentWork/Choices")]
    public Task<IActionResult> Choices() => AnswerAsync(async () => await issues.GetChoicesAsync(HttpContext.RequestAborted));

    /// <summary>Keeps workflow, repositories and prompt of an issue, and whether the person is done with it. Writes nothing to Jira or the files.</summary>
    [HttpPost("/AgentWork/Choice")]
    public Task<IActionResult> Choice([FromBody] AgentWorkChoiceRequest? request) => AnswerAsync(async () => await issues.SaveChoiceAsync(request, HttpContext.RequestAborted));

    private Task<IActionResult> FromJiraAsync(Func<JiraSession, Task<object>> read) =>
        AnswerAsync(async () =>
        {
            var session = await jiraAuth.GetCurrentSessionAsync(HttpContext) ?? throw new AiUserException(localizer["AgentWork.Error.Jira"].Value);
            try
            {
                return await read(session);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or AiUserException))
            {
                throw new AiUserException(JiraErrorHelper.ToUserMessage(ex, localizer["AgentWork.Error.JiraRead"].Value, localizer["Jira.SessionExpired"].Value));
            }
        });

    /// <param name="failed">What is said when a file could not be reached.</param>
    private async Task<IActionResult> AnswerAsync(Func<Task<object>> read, string failed = "AgentWork.Error.Read")
    {
        try
        {
            return Json(JiraApiResponse<object>.Ok(await read()));
        }
        catch (AiUserException ex)
        {
            return Json(JiraApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Json(JiraApiResponse<object>.Fail(localizer[failed].Value));
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new EmptyResult();
        }
    }
}
