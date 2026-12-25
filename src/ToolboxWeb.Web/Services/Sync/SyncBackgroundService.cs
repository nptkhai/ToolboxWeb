using System.Globalization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>
/// Desktop only: once a minute asks the linked site whether the person asked for something there, and
/// syncs by itself when that is turned on. Whatever needs a look first waits on the page
/// (<see cref="DeviceSyncSettings.NeedsReview"/>, <see cref="DeviceSyncSettings.Offer"/>).
/// </summary>
public sealed class SyncBackgroundService(IServiceScopeFactory scopes, DeviceFileStore device, IDeviceOwnerService owners, ILogger<SyncBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    // These do not pass by themselves: asking every minute would only fill the logs of both sides.
    private static readonly TimeSpan AfterRefusal = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A background task has no request culture; its log lines are written in the app's default language.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("vi-VN");
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = Every;
            try
            {
                if (device.Read().Sync is not null && owners.OwnerId is { } userId)
                {
                    wait = await TickAsync(userId, DateTime.UtcNow, stoppingToken) ? Every : AfterRefusal;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Syncing in the background failed.");
            }

            await Task.Delay(wait, stoppingToken);
        }
    }

    /// <summary>False when the site refuses this computer.</summary>
    internal async Task<bool> TickAsync(string userId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<ISyncClientService>();
        var (asked, error) = await sync.AskSiteAsync((site, ct) => site.AskedAsync(ct), cancellationToken);
        if (asked is null)
        {
            return error is SyncErrors.Unreachable or SyncErrors.TooMany or SyncErrors.Failed;
        }

        foreach (var request in asked)
        {
            if (await AnswerAsync(sync, userId, request, cancellationToken) is { } outcome)
            {
                await sync.AskSiteAsync(async (site, ct) =>
                {
                    await site.AnswerAsync(request.Id, new SyncAnswer(outcome), ct);
                    return outcome;
                }, cancellationToken);
            }
        }

        if (sync.Link is { AutoMinutes: > 0, NeedsReview: false, FirstDone: true } link
            && (link.LastTryAtUtc is not { } last || last <= nowUtc.AddMinutes(-link.AutoMinutes)))
        {
            await sync.RunAsync(userId, SyncDirection.Both, cancellationToken: cancellationToken);
        }

        return true;
    }

    /// <summary>What to tell the site; null to look at it again in a minute.</summary>
    private async Task<string?> AnswerAsync(ISyncClientService sync, string userId, SyncAsked request, CancellationToken cancellationToken)
    {
        switch (request.Kind)
        {
            case SyncRequestKinds.Backup when request.BackupId is { } backup:
                // Never put back without the person: it would replace what is here.
                device.Update(file => file.Sync is null ? file : file with { Sync = file.Sync with { Offer = new DeviceSyncOffer(request.Id, backup, request.CreatedAtUtc) } });
                return SyncOutcomes.Review;
            case SyncRequestKinds.Pull or SyncRequestKinds.Both:
                var run = await sync.RunAsync(userId, request.Kind == SyncRequestKinds.Pull ? SyncDirection.Pull : SyncDirection.Both, cancellationToken: cancellationToken);
                return run switch
                {
                    { Done: true } => SyncOutcomes.Done,
                    { Preview: not null } => SyncOutcomes.Review,
                    { Error: SyncErrors.Busy or SyncErrors.Unreachable or SyncErrors.TooMany } => null,
                    _ => SyncOutcomes.Failed
                };
            default:
                return SyncOutcomes.Failed;
        }
    }
}
