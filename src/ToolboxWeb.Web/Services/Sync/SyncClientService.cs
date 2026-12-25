using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Backup;

namespace ToolboxWeb.Web.Services.Sync;

/// <summary>What a sync would do to one kind.</summary>
/// <param name="Hold">Left alone because the sync only goes one way.</param>
public sealed record SyncKindPreview(string Kind, int Receive, int Send, int DeleteHere, int DeleteThere, int Conflicts, int Hold);

/// <param name="Action">receive, send, deleteHere, deleteThere, conflict or hold.</param>
public sealed record SyncPreviewLine(string Kind, string Title, string Action);

/// <param name="Lines">The first items of the lists, deletions and conflicts first.</param>
/// <param name="Deletes">Sent back with the confirmation: a sync that would by then delete more asks again.</param>
public sealed record SyncPreview(SyncDirection Direction, bool First, bool Large, bool Rewound, IReadOnlyList<SyncKindPreview> Kinds, IReadOnlyList<SyncPreviewLine> Lines, int Deletes)
{
    public bool HasWork => Kinds.Any(x => x.Receive + x.Send + x.DeleteHere + x.DeleteThere + x.Conflicts > 0);
}

/// <param name="Error">One of <see cref="SyncErrors"/>.</param>
/// <param name="Preview">Set when the person has to confirm first: nothing was changed.</param>
public sealed record SyncRun(string? Error = null, SyncPreview? Preview = null, DeviceSyncResult? Result = null)
{
    public bool Done => Result is not null;
}

/// <summary>
/// Desktop: links this computer to an account of the IIS site and syncs with it. The desktop does the
/// comparing; the site only answers, because nothing can connect to a desktop.
/// </summary>
public interface ISyncClientService
{
    DeviceSyncSettings? Link { get; }

    /// <summary>Links with the text copied from the site; the error, or null.</summary>
    Task<string?> LinkAsync(string? code, CancellationToken cancellationToken = default);

    /// <summary>Forgets the link here, and on the site when it can be reached. The data stays.</summary>
    Task UnlinkAsync(string userId, CancellationToken cancellationToken = default);

    void SetAuto(int minutes);

    /// <summary>What a sync would do now; changes nothing.</summary>
    Task<SyncRun> PreviewAsync(string userId, SyncDirection direction, CancellationToken cancellationToken = default);

    /// <summary>Syncs, or answers a preview when the person should look first (the first time, after a restore, many deletions).</summary>
    /// <param name="confirmedDeletes">The preview's <see cref="SyncPreview.Deletes"/> once confirmed; null when nobody was asked.</param>
    Task<SyncRun> RunAsync(string userId, SyncDirection direction, int? confirmedDeletes = null, CancellationToken cancellationToken = default);

    /// <summary>Runs one call against the linked site; the answer, or the error.</summary>
    Task<(T? Value, string? Error)> AskSiteAsync<T>(Func<ISyncRemote, CancellationToken, Task<T>> call, CancellationToken cancellationToken = default) where T : class;
}

/// <summary>One sync at a time, whoever starts it.</summary>
public sealed class SyncGate
{
    public SemaphoreSlim Turn { get; } = new(1, 1);
}

public sealed class SyncClientService(
    ApplicationDbContext db,
    ISyncRecordStore records,
    IUserBackupService backups,
    ISyncConflictService conflicts,
    ISyncRemoteFactory remotes,
    DeviceFileStore device,
    IDeviceLicenseService licenses,
    IDataProtectionProvider protection,
    SyncGate gate,
    IActivityLogService activityLog,
    IStringLocalizer<SharedResource> localizer,
    ILogger<SyncClientService> logger) : ISyncClientService
{
    public static readonly IReadOnlyList<int> AutoChoices = [0, 5, 15, 30, 60];

    private const int MaxLines = 60;
    private const int BatchItems = 200;
    private const int BatchCharacters = 3_000_000;
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);

    private readonly IDataProtector _protector = protection.CreateProtector("Toolkit.Desktop.SyncToken.v1");

    private sealed record Work(
        SyncHasher Hasher,
        SyncManifest Manifest,
        Dictionary<(string Kind, string Key), SyncItem> Items,
        Dictionary<(string Kind, string Key), string> Pairs,
        Dictionary<(string Kind, string Key), SyncRemoteItem> Fetched,
        SyncPlan Plan,
        SyncPreview Preview);

    public DeviceSyncSettings? Link => device.Read().Sync;

    public async Task<string?> LinkAsync(string? code, CancellationToken cancellationToken = default)
    {
        if (SyncLinkCode.Read(code) is not { } link)
        {
            return SyncErrors.BadCode;
        }

        await gate.Turn.WaitAsync(cancellationToken);
        try
        {
            using var remote = remotes.Open(link.Address, link.Token);
            var hello = await remote.HelloAsync(new SyncHelloRequest(Environment.MachineName, AppVersion.Version), cancellationToken);
            // Hashes of an earlier link were made with another key and say nothing here.
            await db.SyncBaseItems.ExecuteDeleteAsync(cancellationToken);
            device.Update(file => file with { Sync = new DeviceSyncSettings(link.Address, _protector.Protect(link.Token), hello.Account, DateTime.UtcNow, hello.Counter) });
            return null;
        }
        catch (SyncRemoteException ex)
        {
            logger.LogWarning(ex, "Could not link with {Address}.", link.Address);
            return ex.Code;
        }
        finally
        {
            gate.Turn.Release();
        }
    }

    public async Task UnlinkAsync(string userId, CancellationToken cancellationToken = default)
    {
        await gate.Turn.WaitAsync(cancellationToken);
        try
        {
            if (Link is { } link && TokenOf(link) is { } token)
            {
                try
                {
                    using var remote = remotes.Open(link.ServerUrl, token);
                    await remote.UnlinkAsync(cancellationToken);
                }
                catch (SyncRemoteException ex)
                {
                    // The site can still remove it from its own list.
                    logger.LogInformation(ex, "The site was not told that this computer is no longer linked.");
                }
            }

            await db.SyncBaseItems.Where(x => x.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            device.Update(file => file with { Sync = null });
        }
        finally
        {
            gate.Turn.Release();
        }
    }

    public void SetAuto(int minutes)
    {
        if (AutoChoices.Contains(minutes))
        {
            Change(link => link with { AutoMinutes = minutes });
        }
    }

    public Task<SyncRun> PreviewAsync(string userId, SyncDirection direction, CancellationToken cancellationToken = default) =>
        GuardAsync(async (link, remote) => new SyncRun(Preview: (await PrepareAsync(userId, direction, link, remote, cancellationToken)).Preview), cancellationToken);

    public Task<SyncRun> RunAsync(string userId, SyncDirection direction, int? confirmedDeletes = null, CancellationToken cancellationToken = default) =>
        GuardAsync(async (link, remote) =>
        {
            var work = await PrepareAsync(userId, direction, link, remote, cancellationToken);
            var ask = !link.FirstDone || link.NeedsReview || work.Manifest.Review || work.Preview.Rewound || work.Plan.Large;
            if (confirmedDeletes is { } seen ? work.Plan.Deletes > seen : ask)
            {
                Change(x => x with { NeedsReview = true });
                return new SyncRun(Preview: work.Preview);
            }

            return new SyncRun(Result: await ExecuteAsync(userId, link, remote, work, cancellationToken));
        }, cancellationToken);

    /// <summary>Reads both sides and decides; writes nothing.</summary>
    private async Task<Work> PrepareAsync(string userId, SyncDirection direction, DeviceSyncSettings link, ISyncRemote remote, CancellationToken cancellationToken)
    {
        var hasher = SyncHasher.ForToken(SyncDeviceService.HashOf(TokenOf(link)!));
        var asked = DateTime.UtcNow;
        var manifest = await remote.ManifestAsync(cancellationToken);
        var ahead = manifest.TimeUtc - (asked + ((DateTime.UtcNow - asked) / 2));
        if (ahead.Duration() < ClockTolerance)
        {
            ahead = TimeSpan.Zero;
        }

        // The site's database was put back from an older copy: what is missing there was not deleted.
        var rewound = manifest.Counter < link.Counter;
        var known = rewound
            ? []
            : await db.SyncBaseItems.AsNoTracking().Where(x => x.UserId == userId).ToDictionaryAsync(x => (x.Kind, x.Key), x => (x.LocalHash, x.RemoteHash), cancellationToken);

        var items = await records.ReadAsync(userId, cancellationToken);
        var here = items.Select(x => x.Id).ToHashSet();
        var there = manifest.Marks.Select(x => x.Id).ToHashSet();
        // Items made on both sides before they were linked, like the built-in prompts.
        var pairs = SyncItems.Pair(
            items.Where(x => !there.Contains(x.Id) && !known.ContainsKey(x.Id)).Select(x => (x.Kind, x.Key, x.Match)),
            manifest.Marks.Where(x => !here.Contains(x.Id) && !known.ContainsKey(x.Id)).Select(x => (x.Kind, x.Key, x.Match)));
        items = SyncItems.WithKeys(items, pairs);
        var byKey = items.ToDictionary(x => x.Id);

        var plan = SyncPlanner.Plan(items.Select(hasher.Mark).ToList(), manifest.Marks, known, direction, ahead);

        // The other version of what both sides changed: to keep the one that loses, and to see whether they really differ.
        var fetched = new Dictionary<(string Kind, string Key), SyncRemoteItem>();
        await FetchAsync(remote, plan.Steps.Where(x => x.Conflict).Select(x => x.Id), fetched, cancellationToken);
        plan = plan with
        {
            Steps = plan.Steps.Select(x => x.Conflict && fetched.TryGetValue(x.Id, out var other) && SyncItems.SameText(byKey[x.Id], other.Item) ? x with { Conflict = false } : x).ToList()
        };

        return new Work(hasher, manifest, byKey, pairs, fetched, plan, PreviewOf(plan, direction, !link.FirstDone, rewound));
    }

    private async Task<DeviceSyncResult> ExecuteAsync(string userId, DeviceSyncSettings link, ISyncRemote remote, Work work, CancellationToken cancellationToken)
    {
        var steps = work.Plan.Steps;
        var pull = steps.Where(x => x.Action == SyncAction.Pull).ToList();
        var push = steps.Where(x => x.Action == SyncAction.Push).ToList();
        var merge = steps.Where(x => x.Action == SyncAction.Merge).ToList();
        var deleteHere = steps.Where(x => x.Action == SyncAction.DeleteLocal).ToList();
        var deleteThere = steps.Where(x => x.Action == SyncAction.DeleteRemote).ToList();
        await FetchAsync(remote, pull.Concat(merge).Select(x => x.Id).Where(x => !work.Fetched.ContainsKey(x)), work.Fetched, cancellationToken);

        if (pull.Count + merge.Count + deleteHere.Count > 0)
        {
            await backups.EnsureBeforeSyncAsync(userId, link.FirstDone ? null : link.LinkedAtUtc, cancellationToken);
        }

        int received, deletedHere, skipped, kept = 0;
        var outgoing = push.Select(x => new SyncUpsert(work.Items[x.Id], x.Remote?.Hash)).ToList();

        // Here first, in one transaction with what is remembered about it.
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await records.RenameAsync(userId, work.Pairs, cancellationToken);
            var upserts = pull.Where(x => work.Fetched.ContainsKey(x.Id)).Select(x => new SyncUpsert(work.Fetched[x.Id].Item, x.Local?.Hash)).ToList();
            foreach (var step in merge.Where(x => work.Fetched.ContainsKey(x.Id)))
            {
                var mixed = Mix(work.Items[step.Id], work.Fetched[step.Id].Item, localIsNewer: step.Local!.ChangedAtUtc > step.Remote!.ChangedAtUtc);
                upserts.Add(new SyncUpsert(mixed, step.Local.Hash));
                outgoing.Add(new SyncUpsert(mixed, step.Remote.Hash));
            }

            var applied = await records.ApplyAsync(userId, work.Hasher, upserts, deleteHere.Select(x => new SyncDelete(x.Kind, x.Key, x.Local!.Hash)).ToList(), work.Plan.CountsHere, cancellationToken);
            var ok = applied.Where(x => x.Status == SyncApplyStatus.Applied).ToDictionary(x => (x.Kind, x.Key), x => x.Hash);
            received = pull.Count(x => Shows(x.Kind) && ok.ContainsKey(x.Id));
            deletedHere = deleteHere.Count(x => ok.ContainsKey(x.Id));
            skipped = applied.Count - ok.Count;

            var remember = steps.Where(x => x.Action == SyncAction.Remember).Select(x => (x.Id, Local: x.Local!.Hash, Remote: x.Remote!.Hash))
                .Concat(pull.Where(x => ok.GetValueOrDefault(x.Id) is not null).Select(x => (x.Id, Local: ok[x.Id]!, Remote: work.Fetched[x.Id].Hash)));
            await RememberAsync(userId, remember, deleteHere.Where(x => ok.ContainsKey(x.Id)).Select(x => x.Id).Concat(work.Plan.Forget), work.Preview.Rewound, cancellationToken);
            foreach (var step in pull.Where(x => x.Conflict && ok.ContainsKey(x.Id)))
            {
                conflicts.Keep(userId, work.Items[step.Id], wasLocal: true);
                kept++;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        await records.DropOldAvatarsAsync(userId, cancellationToken);
        if (received + deletedHere > 0)
        {
            Change(x => x with { Revision = x.Revision + 1 });
        }

        // Then the site, in pieces; each is remembered at once, so a sync that is cut off goes on from there.
        var conflicting = push.Where(x => x.Conflict).Select(x => x.Id).ToHashSet();
        var sent = 0;
        var deletedThere = 0;
        var batches = Batches(outgoing).ToList();
        if (deleteThere.Count > 0 || (work.Plan.CountsThere.Count > 0 && batches.Count == 0))
        {
            batches.Add([]);
        }

        for (var i = 0; i < batches.Count; i++)
        {
            var last = i == batches.Count - 1;
            var applied = await remote.ApplyAsync(new SyncApplyRequest(
                batches[i],
                // Together, so the site sees that a group goes with everything in it.
                last ? deleteThere.Select(x => new SyncDelete(x.Kind, x.Key, x.Remote!.Hash)).ToList() : [],
                last ? work.Plan.CountsThere.ToList() : []), cancellationToken);
            var ok = applied.Where(x => x.Status == SyncApplyStatus.Applied).ToDictionary(x => (x.Kind, x.Key), x => x.Hash);
            skipped += applied.Count - ok.Count;
            sent += batches[i].Count(x => Shows(x.Item.Kind) && ok.ContainsKey(x.Item.Id));
            deletedThere += last ? deleteThere.Count(x => ok.ContainsKey(x.Id)) : 0;

            await RememberAsync(
                userId,
                // What was read here, not what is here by now: an edit made meanwhile is still a change next time.
                batches[i].Where(x => ok.GetValueOrDefault(x.Item.Id) is not null).Select(x => (x.Item.Id, Local: work.Hasher.Hash(x.Item), Remote: ok[x.Item.Id]!)),
                last ? deleteThere.Where(x => ok.ContainsKey(x.Id)).Select(x => x.Id) : [],
                forgetAll: false,
                cancellationToken);
            foreach (var item in batches[i].Where(x => conflicting.Contains(x.Item.Id) && ok.ContainsKey(x.Item.Id)))
            {
                conflicts.Keep(userId, work.Fetched[item.Item.Id].Item, wasLocal: false);
                kept++;
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        await conflicts.PurgeAsync(userId, cancellationToken);

        var finished = await remote.FinishAsync(new SyncFinishRequest(received, sent, deletedHere + deletedThere), cancellationToken);
        var result = new DeviceSyncResult(received, sent, deletedHere, deletedThere, kept, skipped);
        Change(x => x with { Counter = finished.Counter, FirstDone = true, NeedsReview = false, LastSyncAtUtc = DateTime.UtcNow, LastResult = result });
        if (received + sent + deletedHere + deletedThere > 0)
        {
            await activityLog.LogAsync(userId, ActivityActionType.Update, ActivityEntityType.DataSync, null,
                localizer["ActivityLog.SyncedWithSite", received, sent, deletedHere + deletedThere].Value);
        }

        return result;
    }

    public async Task<(T? Value, string? Error)> AskSiteAsync<T>(Func<ISyncRemote, CancellationToken, Task<T>> call, CancellationToken cancellationToken = default) where T : class
    {
        if (Link is not { } link)
        {
            return (null, SyncErrors.NotLinked);
        }

        if (TokenOf(link) is not { } token)
        {
            return (null, SyncErrors.Token);
        }

        try
        {
            using var remote = remotes.Open(link.ServerUrl, token);
            return (await call(remote, cancellationToken), null);
        }
        catch (SyncRemoteException ex)
        {
            return (null, ex.Code);
        }
    }

    private async Task<SyncRun> GuardAsync(Func<DeviceSyncSettings, ISyncRemote, Task<SyncRun>> work, CancellationToken cancellationToken)
    {
        if (Link is null)
        {
            return new SyncRun(SyncErrors.NotLinked);
        }

        // Syncing writes the person's data, which an ended license does not allow.
        if (licenses.GetStatus() is { IsReadOnly: true } or { IsBlocked: true })
        {
            return new SyncRun(SyncErrors.License);
        }

        if (!await gate.Turn.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            return new SyncRun(SyncErrors.Busy);
        }

        string? error = SyncErrors.Failed;
        try
        {
            if (Link is not { } link)
            {
                return new SyncRun(error = SyncErrors.NotLinked);
            }

            if (TokenOf(link) is not { } token)
            {
                return new SyncRun(error = SyncErrors.Token);
            }

            using var remote = remotes.Open(link.ServerUrl, token);
            var run = await work(link, remote);
            error = run.Error;
            return run;
        }
        catch (SyncRemoteException ex)
        {
            logger.LogWarning(ex, "Syncing with the site stopped.");
            return new SyncRun(error = ex.Code);
        }
        finally
        {
            Change(x => x with { LastTryAtUtc = DateTime.UtcNow, LastError = error });
            gate.Turn.Release();
        }
    }

    // Activity lines travel along, but nobody made or changed them: counting them would announce a
    // change, and write another line, after every sync.
    private static bool Shows(string kind) => kind != SyncKinds.Activity;

    private void Change(Func<DeviceSyncSettings, DeviceSyncSettings> change) =>
        device.Update(file => file.Sync is null ? file : file with { Sync = change(file.Sync) });

    /// <summary>Null when the keys of this data folder changed: the link has to be made again.</summary>
    private string? TokenOf(DeviceSyncSettings link)
    {
        try
        {
            return _protector.Unprotect(link.ProtectedToken);
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "The saved link to the site could not be decrypted.");
            return null;
        }
    }

    private static async Task FetchAsync(ISyncRemote remote, IEnumerable<(string Kind, string Key)> ids, Dictionary<(string Kind, string Key), SyncRemoteItem> into, CancellationToken cancellationToken)
    {
        foreach (var part in ids.Select(x => new SyncKey(x.Kind, x.Key)).Chunk(BatchItems))
        {
            foreach (var item in await remote.ItemsAsync([.. part], cancellationToken))
            {
                into[item.Item.Id] = item;
            }
        }
    }

    // Groups before their sub-notes and to-dos before the sessions that name them, across the pieces too.
    private static IEnumerable<List<SyncUpsert>> Batches(List<SyncUpsert> items)
    {
        var order = SyncKinds.All.Select((kind, i) => (kind, i)).ToDictionary(x => x.kind, x => x.i);
        var batch = new List<SyncUpsert>();
        var size = 0;
        foreach (var item in items.OrderBy(x => order[x.Item.Kind]).ThenBy(x => x.Item.ParentKey is null ? 0 : 1))
        {
            var length = 500 + (item.Item.Note?.Content.Length ?? item.Item.Prompt?.Content.Length ?? item.Item.Avatar?.Base64.Length ?? 0);
            if (batch.Count > 0 && (batch.Count >= BatchItems || size + length > BatchCharacters))
            {
                yield return batch;
                batch = [];
                size = 0;
            }

            batch.Add(item);
            size += length;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    private async Task RememberAsync(string userId, IEnumerable<((string Kind, string Key) Id, string Local, string Remote)> items,
        IEnumerable<(string Kind, string Key)> forget, bool forgetAll, CancellationToken cancellationToken)
    {
        if (forgetAll)
        {
            await db.SyncBaseItems.Where(x => x.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        }

        var rows = await db.SyncBaseItems.Where(x => x.UserId == userId).ToDictionaryAsync(x => (x.Kind, x.Key), cancellationToken);
        foreach (var (id, local, remote) in items.Where(x => x.Id.Kind != SyncKinds.Activity))
        {
            if (!rows.TryGetValue(id, out var row))
            {
                rows[id] = row = new SyncBaseItem { UserId = userId, Kind = id.Kind, Key = id.Key };
                db.SyncBaseItems.Add(row);
            }

            row.LocalHash = local;
            row.RemoteHash = remote;
        }

        db.SyncBaseItems.RemoveRange(forget.Where(rows.ContainsKey).Select(x => rows[x]));
    }

    // A project that one side keeps from AI stays kept from it on both.
    private static SyncItem Mix(SyncItem local, SyncItem remote, bool localIsNewer)
    {
        var newer = localIsNewer ? local : remote;
        return newer with { Ai = newer.Ai! with { BlockedProjects = local.Ai!.BlockedProjects.Union(remote.Ai!.BlockedProjects, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() } };
    }

    private static SyncPreview PreviewOf(SyncPlan plan, SyncDirection direction, bool first, bool rewound)
    {
        static string? Name(SyncStep step) => step switch
        {
            { Action: SyncAction.Hold } => "hold",
            { Conflict: true } => "conflict",
            { Action: SyncAction.Pull } => "receive",
            { Action: SyncAction.Push } => "send",
            { Action: SyncAction.DeleteLocal } => "deleteHere",
            { Action: SyncAction.DeleteRemote } => "deleteThere",
            _ => null
        };
        string[] order = ["deleteHere", "deleteThere", "conflict", "receive", "send", "hold"];
        var named = plan.Steps.Select(x => (Step: x, Name: Name(x))).Where(x => x.Name is not null).ToList();
        var kinds = SyncKinds.All.Select(kind =>
        {
            int Count(string name) => named.Count(x => x.Step.Kind == kind && x.Name == name);
            return new SyncKindPreview(kind, Count("receive"), Count("send"), Count("deleteHere"), Count("deleteThere"), Count("conflict"), Count("hold"));
        }).Where(x => x.Receive + x.Send + x.DeleteHere + x.DeleteThere + x.Conflicts + x.Hold > 0).ToList();
        // Hundreds of activity lines say nothing one by one.
        var lines = named.Where(x => x.Step.Kind != SyncKinds.Activity).OrderBy(x => Array.IndexOf(order, x.Name)).Take(MaxLines)
            .Select(x => new SyncPreviewLine(x.Step.Kind, x.Step.Title ?? x.Step.Key, x.Name!)).ToList();
        return new SyncPreview(direction, first, plan.Large, rewound, kinds, lines, plan.Deletes);
    }
}
