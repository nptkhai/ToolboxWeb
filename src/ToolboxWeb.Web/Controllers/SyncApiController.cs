using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Sync;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// What a linked desktop calls on the IIS site (docs/BACKUP_SYNC.md). Signed in by its token
/// (<see cref="SyncDeviceAuthentication"/>), which also answers 404 everywhere but on that site. No
/// cookie is read, so a web page cannot use a visitor's sign-in here.
/// </summary>
[NotInWebMode]
[ApiController]
[Route("api/sync")]
[Authorize(AuthenticationSchemes = SyncDeviceAuthentication.SchemeName)]
[EnableRateLimiting(RateLimit)]
[RequestSizeLimit(MaxBody)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SyncApiController(ISyncServerService sync, IUserBackupService backups) : ControllerBase
{
    public const string RateLimit = "sync";

    /// <summary>What IIS itself lets through by default is 30,000,000 bytes; the desktop sends far smaller pieces.</summary>
    public const int MaxBody = 28 * 1024 * 1024;

    private Domain.SyncDevice Device => SyncDeviceAuthentication.DeviceOf(HttpContext);

    private bool Private => SyncDeviceAuthentication.IsPrivate(HttpContext);

    [HttpPost("hello")]
    public async Task<IActionResult> Hello(SyncHelloRequest request) => Answer(await sync.HelloAsync(Device, request, HttpContext.RequestAborted));

    [HttpGet("manifest")]
    public async Task<IActionResult> Manifest() => Answer(await sync.ManifestAsync(Device, HttpContext.RequestAborted));

    [HttpPost("items")]
    public async Task<IActionResult> Items([FromBody] List<SyncKey> keys) => Answer(await sync.ItemsAsync(Device, keys, Private, HttpContext.RequestAborted));

    [HttpPost("apply")]
    public async Task<IActionResult> Apply()
    {
        SyncApplyRequest? request;
        try
        {
            // Read with the options both sides hash with, not with those of the pages.
            request = await Request.ReadFromJsonAsync<SyncApplyRequest>(SyncProtocol.Json, HttpContext.RequestAborted);
        }
        catch (JsonException)
        {
            request = null;
        }

        return request is null ? BadRequest(new { code = SyncErrors.Failed }) : Answer(await sync.ApplyAsync(Device, request, Private, HttpContext.RequestAborted));
    }

    [HttpPost("finish")]
    public async Task<IActionResult> Finish(SyncFinishRequest request) => Answer(await sync.FinishAsync(Device, request, HttpContext.RequestAborted));

    [HttpGet("requests")]
    public async Task<IActionResult> Asked() => Answer(await sync.AskedAsync(Device, HttpContext.RequestAborted));

    [HttpPost("requests/{id:int}")]
    public async Task<IActionResult> Answered(int id, SyncAnswer answer)
    {
        await sync.AnswerAsync(Device, id, answer, HttpContext.RequestAborted);
        return NoContent();
    }

    [HttpGet("backups")]
    public async Task<IActionResult> Backups() => Answer(await backups.ListAsync(Device.UserId, HttpContext.RequestAborted));

    [HttpGet("backups/{id}")]
    public async Task<IActionResult> Backup(string id) =>
        await sync.BackupAsync(Device, id, Private, HttpContext.RequestAborted) is { } backup ? Answer(backup) : NotFound(new { code = SyncErrors.Gone });

    [HttpDelete("link")]
    public async Task<IActionResult> Unlink([FromServices] ISyncDeviceService devices)
    {
        await devices.RemoveAsync(Device.UserId, Device.Id, HttpContext.RequestAborted);
        return NoContent();
    }

    private static JsonResult Answer(object value) => new(value, SyncProtocol.Json);
}
