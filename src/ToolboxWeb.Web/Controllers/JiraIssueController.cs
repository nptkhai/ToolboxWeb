using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Net.Http.Headers;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// The files and comments in the detail of an issue, for every Jira screen that has one
/// (Content/js/jira-issue-view.js, Content/js/jira-attachments.js). Files are read from Jira with the
/// signed-in person's own session and passed on as they arrive: nothing is stored here, and Jira
/// decides who may see them. The issue itself comes from GET /JiraWorkflow/Issue.
/// </summary>
[Authorize(Policy = "JiraOnly")]
public class JiraIssueController : Controller
{
    private const long MaxUploadRequest = JiraIssueService.MaxFileBytes + 1024 * 1024;

    private readonly IJiraAuthService _jiraAuth;
    private readonly IJiraIssueService _issues;
    private readonly ICurrentUserService _currentUser;
    private readonly IStringLocalizer<SharedResource> _localizer;

    public JiraIssueController(IJiraAuthService jiraAuth, IJiraIssueService issues, ICurrentUserService currentUser, IStringLocalizer<SharedResource> localizer)
    {
        _jiraAuth = jiraAuth;
        _issues = issues;
        _currentUser = currentUser;
        _localizer = localizer;
    }

    /// <summary>
    /// Opens an issue on Jira by its key, for Ctrl+K, which does not know where Jira is. The address
    /// comes from the person's own session, never from the request. Reads nothing from Jira.
    /// </summary>
    [HttpGet("/JiraIssue/Open")]
    public async Task<IActionResult> Open([FromQuery] string? key)
    {
        if (!JiraWorkService.IsValidKey(key))
        {
            return NotFound();
        }

        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        return session is null
            // That page says what to do without a session: sign in again, or connect Jira.
            ? RedirectToRoute(ToolboxRouteSlugs.RouteNames.JiraTreeHtml, new { key })
            : Redirect($"{session.BaseUrl.TrimEnd('/')}/browse/{Uri.EscapeDataString(key!)}");
    }

    [HttpGet("/JiraIssue/File")]
    public Task<IActionResult> Attachment([FromQuery] string? id, [FromQuery] bool download = false) => SendAsync(id, thumbnail: false, download);

    [HttpGet("/JiraIssue/Thumbnail")]
    public Task<IActionResult> Thumbnail([FromQuery] string? id) => SendAsync(id, thumbnail: true, download: false);

    /// <summary>Whether this person may comment on the issue and attach files to it.</summary>
    [HttpGet("/JiraIssue/Rights")]
    public Task<IActionResult> Rights([FromQuery] string? key) =>
        AnswerAsync(JiraWorkService.IsValidKey(key), async session => await _issues.GetRightsAsync(session, key!, HttpContext.RequestAborted));

    /// <summary>Writes one comment to Jira after the person confirmed it.</summary>
    [HttpPost("/JiraIssue/Comment")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Comment([FromBody] JiraCommentRequest? request) =>
        AnswerAsync(
            JiraWorkService.IsValidKey(request?.Key) && JiraIssueService.IsValidComment(request?.Body),
            async session => await _issues.CommentAsync(session, _currentUser.UserId, request!.Key!, request.Body!));

    /// <summary>Attaches one file in Jira after the person confirmed it.</summary>
    [HttpPost("/JiraIssue/Attach")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxUploadRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequest)]
    public Task<IActionResult> Attach([FromForm] string? key, IFormFile? file) =>
        AnswerAsync(
            JiraWorkService.IsValidKey(key) && file is { Length: > 0 and <= JiraIssueService.MaxFileBytes },
            async session => await _issues.AttachAsync(session, _currentUser.UserId, key!, file!.FileName, file.ContentType, file.Length, file.OpenReadStream));

    private async Task<IActionResult> SendAsync(string? id, bool thumbnail, bool download)
    {
        var session = await _jiraAuth.GetCurrentSessionAsync(HttpContext);
        if (session is null)
        {
            return StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (!JiraClient.IsAttachmentId(id))
        {
            return NotFound();
        }

        JiraFileContent file;
        try
        {
            file = await session.Client.OpenAttachmentAsync(id!, thumbnail, Request.Headers.Range, HttpContext.RequestAborted);
        }
        catch (JiraApiException ex)
        {
            return StatusCode((int)ex.StatusCode == StatusCodes.Status404NotFound ? StatusCodes.Status404NotFound : StatusCodes.Status502BadGateway);
        }
        catch (Exception) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        await using (file)
        {
            var type = download ? null : JiraFileTypes.Inline(file.MimeType, file.Name);
            Response.StatusCode = file.StatusCode;
            Response.ContentType = type ?? JiraFileTypes.Download;
            Response.ContentLength = file.Length;
            Response.Headers[HeaderNames.AcceptRanges] = "bytes";
            Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
            // A file never changes under its id. Only this browser keeps it, and not for long.
            Response.Headers[HeaderNames.CacheControl] = "private, max-age=3600";
            if (file.ContentRange is not null)
            {
                Response.Headers[HeaderNames.ContentRange] = file.ContentRange;
            }

            var disposition = new ContentDispositionHeaderValue(type is null ? "attachment" : "inline");
            disposition.SetHttpFileName(file.Name);
            Response.Headers[HeaderNames.ContentDisposition] = disposition.ToString();
            if (type is null || type.StartsWith("image/", StringComparison.Ordinal))
            {
                // Opened in a tab of its own, an SVG gets no scripts and no access to Toolkit. The
                // browser's PDF viewer needs its scripts, and a video has none.
                Response.Headers[HeaderNames.ContentSecurityPolicy] = "sandbox; default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'";
            }

            await file.Content.CopyToAsync(Response.Body, HttpContext.RequestAborted);
        }

        return new EmptyResult();
    }

    private async Task<IActionResult> AnswerAsync(bool valid, Func<JiraSession, Task<object>> work)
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
            return Json(JiraApiResponse<object>.Ok(await work(session)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Json(JiraApiResponse<object>.Fail(JiraErrorHelper.ToUserMessage(
                ex,
                _localizer["JiraWorkflow.IssueFailed"].Value,
                _localizer["Jira.SessionExpired"].Value,
                _localizer["Jira.NotFound"].Value,
                _localizer["Jira.InvalidRequest"].Value,
                withJiraMessages: true)));
        }
    }
}
