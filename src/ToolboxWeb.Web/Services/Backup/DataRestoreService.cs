using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Services.Backup;

public enum RestoreMode
{
    /// <summary>Only what is not here any more; nothing here changes.</summary>
    AddMissing,

    /// <summary>The account ends up as the backup: changed items go back, newer ones are deleted.</summary>
    Replace
}

public sealed record RestoreCount(string Kind, int New, int Changed, int Deleted, int Same);

public sealed record RestorePreview(IReadOnlyList<RestoreCount> Counts)
{
    public int New => Counts.Sum(x => x.New);
    public int Changed => Counts.Sum(x => x.Changed);
    public int Deleted => Counts.Sum(x => x.Deleted);
    public bool HasWork => New + Changed + Deleted > 0;

    public RestoreCount Of(string kind) => Counts.FirstOrDefault(x => x.Kind == kind) ?? new RestoreCount(kind, 0, 0, 0, 0);
}

/// <summary>Puts items of a backup or a data file back into an account.</summary>
public interface IDataRestoreService
{
    Task<RestorePreview> PreviewAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode mode, CancellationToken cancellationToken = default);

    /// <summary>In one transaction; answers what was done.</summary>
    Task<RestorePreview> RestoreAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode mode, CancellationToken cancellationToken = default);
}

public sealed class DataRestoreService(ApplicationDbContext db, ISyncRecordStore records) : IDataRestoreService
{
    // What a person makes and deletes by hand. The rest is only ever added or put back.
    private static readonly HashSet<string> Replaced = [SyncKinds.Note, SyncKinds.Todo, SyncKinds.Focus, SyncKinds.Link, SyncKinds.Prompt];

    private sealed record Plan(RestorePreview Preview, List<SyncUpsert> Upserts, List<SyncDelete> Deletes);

    public async Task<RestorePreview> PreviewAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode mode, CancellationToken cancellationToken = default) =>
        PlanOf(await records.ReadAsync(userId, cancellationToken), items, mode).Preview;

    public async Task<RestorePreview> RestoreAsync(string userId, IReadOnlyList<SyncItem> items, RestoreMode mode, CancellationToken cancellationToken = default)
    {
        RestorePreview done;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var plan = PlanOf(await records.ReadAsync(userId, cancellationToken), items, mode);
            var applied = await records.ApplyAsync(userId, SyncHasher.Local, plan.Upserts, plan.Deletes, [], cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var refused = applied.Where(x => x.Status != SyncApplyStatus.Applied).Select(x => (x.Kind, x.Key)).ToHashSet();
            done = refused.Count == 0 ? plan.Preview : new RestorePreview(plan.Preview.Counts.Select(count => count with
            {
                New = count.New - plan.Upserts.Count(x => x.Expected is null && x.Item.Kind == count.Kind && refused.Contains(x.Item.Id)),
                Changed = count.Changed - plan.Upserts.Count(x => x.Expected is not null && x.Item.Kind == count.Kind && refused.Contains(x.Item.Id)),
                Deleted = count.Deleted - plan.Deletes.Count(x => x.Kind == count.Kind && refused.Contains((x.Kind, x.Key)))
            }).ToList());
        }

        await records.DropOldAvatarsAsync(userId, cancellationToken);
        return done;
    }

    private static Plan PlanOf(List<SyncItem> current, IReadOnlyList<SyncItem> items, RestoreMode mode)
    {
        var here = current.ToDictionary(x => x.Id);
        // A file from before items had a key of their own, or from a copy that was never synced with this one.
        var there = items.Select(x => x.Id).ToHashSet();
        var pairs = SyncItems.Pair(
            items.Where(x => !here.ContainsKey(x.Id)).Select(x => (x.Kind, x.Key, x.Match)),
            current.Where(x => !there.Contains(x.Id)).Select(x => (x.Kind, x.Key, x.Match)));
        var wanted = SyncItems.WithKeys(items, pairs).DistinctBy(x => x.Id).ToList();

        var now = DateTime.UtcNow;
        var hash = SyncHasher.Local;
        var upserts = new List<SyncUpsert>();
        var same = new List<SyncItem>();
        foreach (var item in wanted.Where(x => SyncKinds.IsKnown(x.Kind)))
        {
            if (!here.TryGetValue(item.Id, out var old))
            {
                // Restored now: that is its newest state, whatever the other copy has.
                upserts.Add(new SyncUpsert(item.Kind == SyncKinds.Activity ? item : item with { ChangedAtUtc = now }, null));
                continue;
            }

            // A file does not say what the password is; that is not a difference.
            var known = item.PasswordKnown ? item : item with { Password = old.Password, PasswordKnown = old.PasswordKnown };
            var before = hash.Hash(old);
            if (mode == RestoreMode.Replace && item.Kind != SyncKinds.Activity && hash.Hash(known) != before)
            {
                upserts.Add(new SyncUpsert(known with { ChangedAtUtc = now }, before));
            }
            else
            {
                same.Add(item);
            }
        }

        var keep = wanted.Select(x => x.Id).ToHashSet();
        var deletes = mode == RestoreMode.Replace
            ? current.Where(x => Replaced.Contains(x.Kind) && !keep.Contains(x.Id)).Select(x => new SyncDelete(x.Kind, x.Key, hash.Hash(x))).ToList()
            : [];

        var counts = SyncKinds.All.Select(kind => new RestoreCount(
            kind,
            upserts.Count(x => x.Item.Kind == kind && x.Expected is null),
            upserts.Count(x => x.Item.Kind == kind && x.Expected is not null),
            deletes.Count(x => x.Kind == kind),
            same.Count(x => x.Kind == kind))).ToList();
        return new Plan(new RestorePreview(counts), upserts, deletes);
    }
}
