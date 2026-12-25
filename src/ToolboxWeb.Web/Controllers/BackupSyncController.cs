using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Extensions;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Sync;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;
using ToolboxWeb.Web.ViewModels;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// "Backup and sync" (docs/BACKUP_SYNC.md): the person's backups on every copy with a database, the
/// linked desktops on the IIS site, and the link and the sync itself on a desktop. What a desktop calls
/// on the site is in <see cref="SyncApiController"/>.
/// </summary>
[NotInWebMode]
[Authorize]
public sealed class BackupSyncController(
    IUserBackupService backups,
    IDataRestoreService restore,
    ISyncConflictService conflicts,
    ISyncDeviceService devices,
    ISyncClientService sync,
    IDeviceLicenseService licenses,
    IDeviceOwnerService owners,
    DeviceFileStore deviceFile,
    AppModeInfo mode,
    IOptionsMonitor<SyncOptions> options,
    ICurrentUserService currentUser,
    IActivityLogService activityLog,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    /// <summary>Where a backup to put back comes from.</summary>
    public enum BackupSource
    {
        Here,

        /// <summary>A backup on the linked site, seen from the desktop.</summary>
        Site
    }

    private string UserId => currentUser.UserId;

    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.BackupSync, Name = ToolboxRouteSlugs.RouteNames.BackupSyncHtml)]
    public Task<IActionResult> Index() => PageAsync();

    private async Task<IActionResult> PageAsync(string? linkError = null) => View("Index", new BackupSyncPageViewModel
    {
        IsDesktop = mode.IsDesktop,
        IsReadOnly = mode.IsDesktop && licenses.GetStatus().IsReadOnly,
        Backups = await backups.ListAsync(UserId, HttpContext.RequestAborted),
        Conflicts = await conflicts.ListAsync(UserId, HttpContext.RequestAborted),
        Devices = mode.IsDesktop ? [] : await devices.ListAsync(UserId, HttpContext.RequestAborted),
        Link = mode.IsDesktop ? sync.Link : null,
        LinkError = linkError
    });

    // ---------------------------------------------------------------- backups, everywhere

    [HttpPost("/backup-sync/backups")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> CreateBackup()
    {
        var backup = await backups.CreateAsync(UserId, BackupReasons.Manual, HttpContext.RequestAborted);
        await LogAsync(ActivityActionType.Create, localizer["ActivityLog.BackupCreated"].Value);
        return Back(localizer["BackupSync.Flash.Created", backup.CreatedAtUtc.ToDisplayAppDateTime()].Value);
    }

    [HttpGet("/backup-sync/backups/{id}")]
    public async Task<IActionResult> DownloadBackup(string id) =>
        await backups.DownloadAsync(UserId, id, HttpContext.RequestAborted) is { } bytes
            ? File(bytes, "application/json", $"toolkit-data-{id[..15]}.json")
            : NotFound();

    [HttpPost("/backup-sync/backups/{id}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteBackup(string id)
    {
        if (!backups.Delete(UserId, id))
        {
            return Back(error: localizer["BackupSync.Flash.BackupGone"].Value);
        }

        await LogAsync(ActivityActionType.Delete, localizer["ActivityLog.BackupDeleted"].Value);
        return Back(localizer["BackupSync.Flash.Deleted"].Value);
    }

    /// <summary>What putting a backup back would do, for the dialog; changes nothing.</summary>
    [HttpPost("/backup-sync/restore/preview")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> PreviewRestore(string id, RestoreMode how, BackupSource from = BackupSource.Here)
    {
        var (items, error) = await OpenAsync(id, from);
        return items is null
            ? Json(new { ok = false, message = error })
            : Json(new { ok = true, preview = View(await restore.PreviewAsync(UserId, items, how, HttpContext.RequestAborted)) });
    }

    [HttpPost("/backup-sync/restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(string id, RestoreMode how, BackupSource from = BackupSource.Here)
    {
        var (items, error) = await OpenAsync(id, from);
        if (items is null)
        {
            return Json(new { ok = false, message = error });
        }

        var done = await backups.RestoreAsync(UserId, items, how, HttpContext.RequestAborted);
        await LogAsync(ActivityActionType.Update, localizer["ActivityLog.BackupRestored", done.New, done.Changed, done.Deleted].Value);
        if (from == BackupSource.Site && sync.Link?.Offer is { } offer && offer.BackupId == id)
        {
            await CloseOfferAsync(offer, SyncOutcomes.Done);
        }

        TempData[TempDataKeys.SuccessMessage] = localizer["BackupSync.Flash.Restored", done.New, done.Changed, done.Deleted].Value;
        return Json(new { ok = true });
    }

    private async Task<(IReadOnlyList<SyncItem>? Items, string? Error)> OpenAsync(string id, BackupSource from)
    {
        if (from == BackupSource.Here)
        {
            var file = await backups.OpenAsync(UserId, id, HttpContext.RequestAborted);
            return file is null ? (null, localizer["BackupSync.Flash.BackupGone"].Value) : (file.Items, null);
        }

        var (backup, error) = await sync.AskSiteAsync((site, ct) => site.BackupAsync(id, ct), HttpContext.RequestAborted);
        return backup is null ? (null, ErrorText(error)) : (backup.Items, null);
    }

    // ---------------------------------------------------------------- replaced versions, everywhere

    [HttpPost("/backup-sync/versions/{id:int}/take")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TakeVersion(int id) =>
        await conflicts.TakeBackAsync(UserId, id, HttpContext.RequestAborted) is { } title
            ? Back(localizer["BackupSync.Flash.VersionTaken", title].Value)
            : Back(error: localizer["BackupSync.Flash.VersionGone"].Value);

    [HttpPost("/backup-sync/versions/{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteVersion(int id) =>
        await conflicts.DropAsync(UserId, id, HttpContext.RequestAborted)
            ? Back(localizer["BackupSync.Flash.VersionDeleted"].Value)
            : Back(error: localizer["BackupSync.Flash.VersionGone"].Value);

    // ---------------------------------------------------------------- the IIS site: linked desktops

    /// <summary>Makes a link and answers the text to paste into the desktop, this once.</summary>
    [HttpPost("/backup-sync/devices")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDevice(string? name)
    {
        if (mode.Mode != AppMode.Server || !options.CurrentValue.Enabled)
        {
            return NotFound();
        }

        // The desktop will use the address of this page, and would refuse it too.
        if (!SyncDeviceAuthentication.IsPrivate(HttpContext) && !options.CurrentValue.AllowHttp)
        {
            return Json(new { ok = false, message = ErrorText(SyncErrors.Insecure) });
        }

        Response.Headers.CacheControl = "no-store";
        var code = await devices.AddAsync(UserId, name, $"{Request.Scheme}://{Request.Host}{Request.PathBase}", HttpContext.RequestAborted);
        if (code is null)
        {
            return Json(new { ok = false, message = localizer["BackupSync.Devices.TooMany", SyncDeviceService.MaxDevices].Value });
        }

        await LogAsync(ActivityActionType.Create, localizer["ActivityLog.SyncDeviceAdded"].Value);
        return Json(new { ok = true, code });
    }

    [HttpPost("/backup-sync/devices/{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveDevice(int id)
    {
        if (await devices.RemoveAsync(UserId, id, HttpContext.RequestAborted) is not { } name)
        {
            return NotFound();
        }

        await LogAsync(ActivityActionType.Delete, localizer["ActivityLog.SyncDeviceRemoved", name].Value);
        return Back(localizer["BackupSync.Flash.DeviceRemoved", name].Value);
    }

    /// <summary>"Send to this computer": the desktop fetches it within a minute while it runs.</summary>
    [HttpPost("/backup-sync/devices/{id:int}/ask")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AskDevice(int id, string kind, string? backupId = null)
    {
        if (kind == SyncRequestKinds.Backup && await backups.OpenAsync(UserId, backupId, HttpContext.RequestAborted) is null)
        {
            return Back(error: localizer["BackupSync.Flash.BackupGone"].Value);
        }

        return await devices.AskAsync(UserId, id, kind, backupId, HttpContext.RequestAborted)
            ? Back(localizer[kind == SyncRequestKinds.Backup ? "BackupSync.Flash.BackupSent" : "BackupSync.Flash.Asked"].Value)
            : NotFound();
    }

    // ---------------------------------------------------------------- a desktop: the link and the sync

    [HttpPost("/backup-sync/link")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Link(string? code)
    {
        if (!mode.IsDesktop)
        {
            return NotFound();
        }

        if (await sync.LinkAsync(code, HttpContext.RequestAborted) is { } error)
        {
            return await PageAsync(error);
        }

        await LogAsync(ActivityActionType.Create, localizer["ActivityLog.SyncLinked", sync.Link!.ServerUrl].Value);
        return Back(localizer["BackupSync.Flash.Linked"].Value);
    }

    [HttpPost("/backup-sync/unlink")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> Unlink()
    {
        if (!mode.IsDesktop || sync.Link is not { } link)
        {
            return NotFound();
        }

        await sync.UnlinkAsync(UserId, HttpContext.RequestAborted);
        await LogAsync(ActivityActionType.Delete, localizer["ActivityLog.SyncUnlinked", link.ServerUrl].Value);
        return Back(localizer["BackupSync.Flash.Unlinked"].Value);
    }

    [HttpPost("/backup-sync/auto")]
    [ValidateAntiForgeryToken]
    public IActionResult SetAuto(int minutes)
    {
        if (!mode.IsDesktop)
        {
            return NotFound();
        }

        sync.SetAuto(minutes);
        return Back(localizer[sync.Link?.AutoMinutes > 0 ? "BackupSync.Flash.AutoOn" : "BackupSync.Flash.AutoOff", sync.Link?.AutoMinutes ?? 0].Value);
    }

    [HttpPost("/backup-sync/preview")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Preview(SyncDirection direction)
    {
        if (!mode.IsDesktop)
        {
            return NotFound();
        }

        return Answer(await sync.PreviewAsync(UserId, direction, HttpContext.RequestAborted));
    }

    /// <param name="deletes">What the person saw in the preview and confirmed; missing on the first click.</param>
    [HttpPost("/backup-sync/run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run(SyncDirection direction, int? deletes = null)
    {
        if (!mode.IsDesktop)
        {
            return NotFound();
        }

        // Not tied to this request: closing the window must not stop it halfway.
        var run = await sync.RunAsync(UserId, direction, deletes, CancellationToken.None);
        if (run.Result is { } result)
        {
            TempData[TempDataKeys.SuccessMessage] = ResultText(result);
        }

        return Answer(run);
    }

    /// <summary>The backups on the linked site.</summary>
    [HttpGet("/backup-sync/site-backups")]
    public async Task<IActionResult> SiteBackups()
    {
        var (list, error) = await sync.AskSiteAsync((site, ct) => site.BackupsAsync(ct), HttpContext.RequestAborted);
        return list is null
            ? Json(new { ok = false, message = ErrorText(error) })
            : Json(new { ok = true, backups = list.Select(x => new { id = x.Id, title = x.CreatedAtUtc.ToDisplayAppDateTime(), detail = BackupText.Detail(x, localizer) }) });
    }

    [HttpPost("/backup-sync/offer/dismiss")]
    [ValidateAntiForgeryToken]
    [AllowWhenUnlicensed]
    public async Task<IActionResult> DismissOffer()
    {
        if (sync.Link?.Offer is { } offer)
        {
            await CloseOfferAsync(offer, SyncOutcomes.Dismissed);
        }

        return Back(localizer["BackupSync.Flash.OfferDismissed"].Value);
    }

    /// <summary>Asked once a minute by open pages of a desktop (Content/js/sync-notice.js).</summary>
    [HttpGet("/backup-sync/state")]
    public IActionResult State()
    {
        Response.Headers.CacheControl = "no-store";
        var link = mode.IsDesktop && owners.OwnerId == UserId ? sync.Link : null;
        return Json(new { revision = link?.Revision ?? 0, review = link is { FirstDone: true, NeedsReview: true }, offer = link?.Offer?.RequestId });
    }

    private async Task CloseOfferAsync(DeviceSyncOffer offer, string outcome)
    {
        deviceFile.Update(file => file.Sync is null ? file : file with { Sync = file.Sync with { Offer = null } });
        // The site only shows it; a lost answer changes nothing.
        await sync.AskSiteAsync(async (site, ct) =>
        {
            await site.AnswerAsync(offer.RequestId, new SyncAnswer(outcome), ct);
            return outcome;
        }, HttpContext.RequestAborted);
    }

    private JsonResult Answer(SyncRun run) => Json(new
    {
        done = run.Done,
        message = run.Error is null ? null : ErrorText(run.Error),
        preview = run.Preview is { } preview
            ? new
            {
                note = preview.Rewound ? localizer["BackupSync.Preview.Rewound"].Value
                    : preview.First ? localizer["BackupSync.Preview.First"].Value
                    : preview.Large ? localizer["BackupSync.Preview.Large"].Value : null,
                hasWork = preview.HasWork || preview.First,
                deletes = preview.Deletes,
                kinds = preview.Kinds.Select(x => new
                {
                    name = localizer["Sync.Kind." + x.Kind].Value,
                    parts = Parts(("receive", x.Receive), ("send", x.Send), ("deleteHere", x.DeleteHere), ("deleteThere", x.DeleteThere), ("conflict", x.Conflicts), ("hold", x.Hold))
                }),
                lines = preview.Lines.Select(x => new { kind = localizer["Sync.Kind." + x.Kind].Value, title = x.Kind switch
                {
                    SyncKinds.Avatar or SyncKinds.AiRules => localizer["Sync.Kind." + x.Kind].Value,
                    _ => x.Title
                }, action = x.Action, actionText = localizer["BackupSync.Action." + x.Action].Value })
            }
            : null
    });

    private object View(RestorePreview preview) => new
    {
        hasWork = preview.HasWork,
        kinds = preview.Counts.Where(x => x.New + x.Changed + x.Deleted > 0).Select(x => new
        {
            name = localizer["Sync.Kind." + x.Kind].Value,
            parts = Parts(("new", x.New), ("changed", x.Changed), ("deleted", x.Deleted))
        })
    };

    private object[] Parts(params (string Action, int Count)[] parts) =>
        parts.Where(x => x.Count > 0).Select(x => (object)new { action = x.Action, text = localizer["BackupSync.Part." + x.Action, x.Count].Value }).ToArray();

    private string ResultText(DeviceSyncResult result) => BackupText.Result(result, localizer);

    private string ErrorText(string? code) => localizer["Sync.Error." + (code ?? SyncErrors.Failed)].Value;

    private Task LogAsync(ActivityActionType action, string text) => activityLog.LogAsync(UserId, action, ActivityEntityType.DataSync, null, text);

    private IActionResult Back(string? message = null, string? error = null)
    {
        if (message is not null)
        {
            TempData[TempDataKeys.SuccessMessage] = message;
        }

        if (error is not null)
        {
            TempData[TempDataKeys.ErrorMessage] = error;
        }

        return RedirectToRoute(ToolboxRouteSlugs.RouteNames.BackupSyncHtml);
    }
}

/// <summary>Sentences the page and its script both show.</summary>
public static class BackupText
{
    /// <summary>"Made by you · 15 notes, 2 quick links · 12 KB".</summary>
    public static string Detail(UserBackupInfo backup, IStringLocalizer localizer)
    {
        var counts = SyncKinds.All.Where(x => x != SyncKinds.Activity && backup.Counts.GetValueOrDefault(x) > 0)
            .Select(x => x is SyncKinds.Avatar or SyncKinds.AiRules or SyncKinds.JiraSettings
                ? localizer["Sync.Kind." + x].Value
                : $"{localizer["Sync.Kind." + x].Value}: {backup.Counts[x]}");
        return string.Join(" · ", new[]
        {
            localizer["BackupSync.Reason." + backup.Reason].Value,
            string.Join(", ", counts),
            Math.Max(0.1, backup.Size / 1024d).ToDisplayNumber(1) + " KB"
        }.Where(x => x.Length > 0));
    }

    public static string Result(DeviceSyncResult result, IStringLocalizer localizer)
    {
        if (result is { Received: 0, Sent: 0, DeletedHere: 0, DeletedThere: 0, Conflicts: 0, Skipped: 0 })
        {
            return localizer["BackupSync.Result.Nothing"].Value;
        }

        var text = localizer["BackupSync.Result.Done", result.Received, result.Sent, result.DeletedHere + result.DeletedThere].Value;
        text += result.Conflicts > 0 ? " " + localizer["BackupSync.Result.Conflicts", result.Conflicts].Value : null;
        return text + (result.Skipped > 0 ? " " + localizer["BackupSync.Result.Skipped", result.Skipped].Value : null);
    }
}
