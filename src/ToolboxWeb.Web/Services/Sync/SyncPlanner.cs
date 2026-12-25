using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Services.Sync;

public enum SyncDirection
{
    Both,

    /// <summary>Only take from the site.</summary>
    Pull,

    /// <summary>Only send to the site.</summary>
    Push
}

public enum SyncAction
{
    /// <summary>Both sides already say the same; only remember it.</summary>
    Remember,
    Pull,
    Push,
    DeleteLocal,
    DeleteRemote,

    /// <summary>Both sides get a mix of both versions (the rules for AI).</summary>
    Merge,

    /// <summary>Left as it is on both sides: a one-way sync does not go that way.</summary>
    Hold
}

/// <param name="Conflict">Both sides changed it since the last sync.</param>
public sealed record SyncStep(string Kind, string Key, SyncAction Action, SyncMark? Local, SyncMark? Remote, bool Conflict = false)
{
    public (string Kind, string Key) Id => (Kind, Key);

    public string? Title => Local?.Title ?? Remote?.Title;
}

/// <param name="Forget">Remembered items that neither side has any more.</param>
/// <param name="Large">It would delete so much that a person should look at it first.</param>
public sealed record SyncPlan(
    IReadOnlyList<SyncStep> Steps,
    IReadOnlyList<SyncCount> CountsHere,
    IReadOnlyList<SyncCount> CountsThere,
    IReadOnlyList<(string Kind, string Key)> Forget,
    bool Large)
{
    public int Deletes => Steps.Count(x => x.Action is SyncAction.DeleteLocal or SyncAction.DeleteRemote);
}

/// <summary>
/// Decides what a sync does, from how each item looks here, on the site, and on both after the last
/// sync (docs/BACKUP_SYNC.md). Pure: reads and writes nothing.
/// </summary>
public static class SyncPlanner
{
    /// <summary>More deletions than this in one sync are shown first…</summary>
    public const int ManyDeletes = 20;

    /// <summary>…and so is losing more than a quarter of one kind, from this many items on.</summary>
    public const int ManyOfAKind = 4;

    /// <param name="known">The hashes after the last sync: here, there.</param>
    /// <param name="remoteAhead">How far the site's clock is ahead of this one.</param>
    public static SyncPlan Plan(
        IReadOnlyCollection<SyncMark> local,
        IReadOnlyCollection<SyncMark> remote,
        IReadOnlyDictionary<(string Kind, string Key), (string Local, string Remote)> known,
        SyncDirection direction = SyncDirection.Both,
        TimeSpan remoteAhead = default)
    {
        var here = local.ToDictionary(x => x.Id);
        var there = remote.ToDictionary(x => x.Id);
        var steps = new Dictionary<(string Kind, string Key), SyncStep>();
        var forget = new List<(string Kind, string Key)>();

        foreach (var id in here.Keys.Union(there.Keys).Union(known.Keys))
        {
            var l = here.GetValueOrDefault(id);
            var r = there.GetValueOrDefault(id);
            (string Local, string Remote)? last = known.TryGetValue(id, out var hashes) ? hashes : null;
            if (l is null && r is null)
            {
                forget.Add(id);
            }
            else if (Decide(l, r, last, remoteAhead) is { } step)
            {
                steps[id] = step;
            }
        }

        KeepGroups(here, there, steps);
        var planned = steps.Values.Select(x => Allow(x, direction)).ToList();
        return new SyncPlan(
            planned,
            direction == SyncDirection.Push ? [] : Counts(there, here),
            direction == SyncDirection.Pull ? [] : Counts(here, there),
            forget,
            IsLarge(planned, here.Values, there.Values));
    }

    private static SyncStep? Decide(SyncMark? l, SyncMark? r, (string Local, string Remote)? last, TimeSpan remoteAhead)
    {
        var (kind, key) = (l ?? r)!.Id;
        SyncStep Step(SyncAction action, bool conflict = false) => new(kind, key, action, l, r, conflict);

        if (kind == SyncKinds.Activity)
        {
            // Lines never change: each side gets the ones it lacks.
            return l is null ? Step(SyncAction.Pull) : r is null ? Step(SyncAction.Push) : null;
        }

        var changedHere = last is null || l?.Hash != last.Value.Local;
        var changedThere = last is null || r?.Hash != last.Value.Remote;
        if (l is null || r is null)
        {
            var isNew = last is null || SyncKinds.NeverDeleted(kind);
            return l is null
                // Gone here. A change over there since then is worth more than the deletion.
                ? Step(isNew || changedThere ? SyncAction.Pull : SyncAction.DeleteRemote)
                : Step(isNew || changedHere ? SyncAction.Push : SyncAction.DeleteLocal);
        }

        if (!changedHere && !changedThere)
        {
            return null;
        }

        if (l.Hash == r.Hash)
        {
            return Step(SyncAction.Remember);
        }

        if (changedHere != changedThere)
        {
            return Step(changedHere ? SyncAction.Push : SyncAction.Pull);
        }

        return kind == SyncKinds.AiRules
            ? Step(SyncAction.Merge, conflict: true)
            : Step(l.ChangedAtUtc + remoteAhead > r.ChangedAtUtc ? SyncAction.Push : SyncAction.Pull, conflict: true);
    }

    /// <summary>A sub-note that stays, or comes back, needs its group on that side too.</summary>
    private static void KeepGroups(
        Dictionary<(string Kind, string Key), SyncMark> here,
        Dictionary<(string Kind, string Key), SyncMark> there,
        Dictionary<(string Kind, string Key), SyncStep> steps)
    {
        SyncAction? ActionOf((string Kind, string Key) id) => steps.GetValueOrDefault(id)?.Action;

        foreach (var group in steps.Values.Where(x => x.Kind == SyncKinds.Note && x.Action is SyncAction.DeleteLocal or SyncAction.DeleteRemote).ToList())
        {
            var deletedThere = group.Action == SyncAction.DeleteLocal;
            // A sub-note that takes the other side's version takes that side's group with it.
            var leaves = deletedThere ? SyncAction.Pull : SyncAction.Push;
            var stays = (deletedThere ? here : there).Values.Any(x => x.Kind == SyncKinds.Note && x.ParentKey == group.Key
                && ActionOf(x.Id) is var action && action != group.Action && action != leaves);
            if (stays)
            {
                steps[group.Id] = group with { Action = deletedThere ? SyncAction.Push : SyncAction.Pull };
            }
        }
    }

    private static SyncStep Allow(SyncStep step, SyncDirection direction)
    {
        var refused = direction switch
        {
            SyncDirection.Pull => step.Conflict || step.Action is SyncAction.Push or SyncAction.DeleteRemote,
            SyncDirection.Push => step.Conflict || step.Action is SyncAction.Pull or SyncAction.DeleteLocal,
            _ => false
        };
        return refused ? step with { Action = SyncAction.Hold } : step;
    }

    // Uses are counted on both sides; the higher number goes to the side that has less.
    private static List<SyncCount> Counts(Dictionary<(string Kind, string Key), SyncMark> from, Dictionary<(string Kind, string Key), SyncMark> to) =>
        from.Values.Where(x => to.TryGetValue(x.Id, out var other) && (x.Count > other.Count || (x.LastUsedAt?.Ticks ?? 0) > (other.LastUsedAt?.Ticks ?? 0)))
            .Select(x => new SyncCount(x.Kind, x.Key, x.Count, x.LastUsedAt)).ToList();

    private static bool IsLarge(List<SyncStep> steps, IReadOnlyCollection<SyncMark> here, IReadOnlyCollection<SyncMark> there)
    {
        var deletes = steps.Where(x => x.Action is SyncAction.DeleteLocal or SyncAction.DeleteRemote).ToList();
        return deletes.Count > ManyDeletes || deletes.GroupBy(x => (x.Kind, x.Action)).Any(group =>
            group.Count() >= ManyOfAKind
            && group.Count() * 4 > (group.Key.Action == SyncAction.DeleteLocal ? here : there).Count(x => x.Kind == group.Key.Kind));
    }
}
