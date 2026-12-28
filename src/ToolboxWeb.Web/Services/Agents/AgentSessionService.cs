using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>
/// The sessions of an AI agent in the person's work folder, from what its hooks report
/// (docs/AI_WORK_PLAN.md, stage 2). A session belongs to the issue its last command names; without
/// one, to the issue whose folder it writes into.
/// </summary>
public interface IAgentSessionService
{
    Task ReceiveAsync(JsonElement body, CancellationToken cancellationToken = default);

    /// <param name="version">What the page has: the sessions come only when something happened since.</param>
    Task<AgentWorkLive> GetLiveAsync(string? version, CancellationToken cancellationToken = default);

    /// <summary>What was done for an issue, oldest first.</summary>
    Task<IReadOnlyList<AgentWorkEvent>> GetTimelineAsync(string? key, CancellationToken cancellationToken = default);
}

public sealed class AgentSessionService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAiConnectionService rules,
    AgentWorkspace workspace,
    AgentLive live,
    IAgentNotifier notifier) : IAgentSessionService
{
    internal static readonly TimeSpan Kept = TimeSpan.FromDays(30);
    private static readonly TimeSpan Shown = TimeSpan.FromHours(24);
    private static readonly TimeSpan LongTurn = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);
    private const int MaxSessions = 60;
    private const int MaxEvents = 500;

    public async Task ReceiveAsync(JsonElement body, CancellationToken cancellationToken = default)
    {
        var own = await rules.GetRulesAsync(cancellationToken);
        if (own.AgentWorkspace is not { } root)
        {
            return;
        }

        var signal = AgentSignalReader.Read(body, root, key => workspace.Read(root).Entries.Any(x => x.Dossier.Key == key));
        if (signal is null)
        {
            return;
        }

        await live.Gate.WaitAsync(cancellationToken);
        try
        {
            var (notice, session, number) = await KeepAsync(signal, cancellationToken);
            live.Heard();
            if (notice is not null && own.AgentNotify)
            {
                notifier.Post(notice, session, number);
            }
        }
        finally
        {
            live.Gate.Release();
        }
    }

    private async Task<(AgentNotice? Notice, int Session, long Signal)> KeepAsync(AgentSignal signal, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var userId = currentUser.UserId;
        await ForgetOldAsync(now, cancellationToken);
        var session = await db.AgentSessions.FirstOrDefaultAsync(x => x.UserId == userId && x.SessionId == signal.SessionId, cancellationToken);
        if (session is null)
        {
            // Sessions of other projects report too: nothing of them is kept.
            if (!signal.IsInside || signal.State == AgentStates.Ended)
            {
                return (null, 0, 0);
            }

            session = new AgentSession { UserId = userId, SessionId = signal.SessionId, Folder = signal.Folder, StartedAt = now, TurnAt = now };
            db.AgentSessions.Add(session);
        }

        var known = session.IssueKey;
        if (signal.Command is { } command)
        {
            (session.IssueKey, session.LinkedBy, session.Steps) = (command.Key, command.IsCommand ? "command" : "mention", command.Steps ?? (command.Key == known ? session.Steps : null));
        }
        else if (signal.FolderKey is { } folder && session.LinkedBy is "" or "folder")
        {
            (session.IssueKey, session.LinkedBy) = (signal.FolderKey, "folder");
        }

        var before = session.State;
        (session.State, session.Reason, session.LastAt) = (signal.State, signal.Reason is null || signal.Phase == "end" ? null : signal.Reason, now);
        if (signal.Kind == AgentKinds.Prompt)
        {
            session.TurnAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (known is null && session.IssueKey is not null)
        {
            // What it read before the first word about an issue was for that issue.
            await db.AgentEvents.Where(x => x.AgentSessionId == session.Id && x.IssueKey == null).ExecuteUpdateAsync(x => x.SetProperty(y => y.IssueKey, session.IssueKey), cancellationToken);
        }

        await AddEventAsync(session, signal, now, cancellationToken);
        if (signal.Said is { Length: > 0 } said)
        {
            live.Said[session.Id] = said;
        }
        else
        {
            live.Said.TryRemove(session.Id, out _);
        }

        var notice = NoticeOf(session, before, now);
        if (notice is not null && live.RunSessions.ContainsKey(session.SessionId))
        {
            // Started here, so it is answered here.
            notice = notice with { Kind = "run." + notice.Kind };
        }

        return (notice, session.Id, live.Signal(session.Id));
    }

    private async Task AddEventAsync(AgentSession session, AgentSignal signal, DateTime now, CancellationToken cancellationToken)
    {
        if (signal.Kind.Length == 0)
        {
            return;
        }

        if (signal.ToolUseId is { } id)
        {
            var other = await db.AgentEvents.FirstOrDefaultAsync(x => x.AgentSessionId == session.Id && x.ToolUseId == id, cancellationToken);
            if (other is not null)
            {
                // The start may come after the end: each report has a program of its own.
                if (signal.Phase == "end")
                {
                    (other.Ok, other.DurationMs) = (signal.Ok, signal.DurationMs);
                    await db.SaveChangesAsync(cancellationToken);
                }

                return;
            }
        }

        db.AgentEvents.Add(new AgentEvent
        {
            AgentSessionId = session.Id, IssueKey = session.IssueKey, At = now, Kind = signal.Kind, Text = signal.Text, Ok = signal.Ok, DurationMs = signal.DurationMs, ToolUseId = signal.ToolUseId
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    internal static AgentNotice? NoticeOf(AgentSession session, string before, DateTime now)
    {
        var name = session.IssueKey ?? (session.Folder.Length > 0 ? session.Folder : "Claude Code");
        return session.State switch
        {
            AgentStates.Asking or AgentStates.Permission => new AgentNotice(session.State, name, session.IssueKey, Patience),
            AgentStates.Failed => new AgentNotice("failed", name, session.IssueKey, TimeSpan.Zero),
            // A short answer needs no message: the person is still looking at it.
            AgentStates.Idle when before != AgentStates.Idle && session.IssueKey is not null && now - session.TurnAt >= LongTurn => new AgentNotice("done", name, session.IssueKey, TimeSpan.Zero),
            _ => null
        };
    }

    private async Task ForgetOldAsync(DateTime now, CancellationToken cancellationToken)
    {
        if (now - live.CleanedAt < TimeSpan.FromHours(12))
        {
            return;
        }

        live.CleanedAt = now;
        var last = now - Kept;
        await db.AgentEvents.Where(x => x.Session!.LastAt < last).ExecuteDeleteAsync(cancellationToken);
        await db.AgentSessions.Where(x => x.LastAt < last).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<AgentWorkLive> GetLiveAsync(string? version, CancellationToken cancellationToken = default)
    {
        // Read before the sessions: what happens meanwhile is asked for again.
        var now = live.Version;
        var userId = currentUser.UserId;
        var lastSignal = live.LastSignalAt ?? AsUtc(await db.AgentSessions.Where(x => x.UserId == userId).MaxAsync(x => (DateTime?)x.LastAt, cancellationToken));
        if (version == now)
        {
            return new AgentWorkLive(now, lastSignal, null);
        }

        var since = DateTime.UtcNow - Shown;
        var rows = await db.AgentSessions.AsNoTracking().Where(x => x.UserId == userId && x.LastAt >= since).OrderByDescending(x => x.LastAt).Take(MaxSessions)
            .Select(x => new { Session = x, Last = db.AgentEvents.Where(y => y.AgentSessionId == x.Id).OrderByDescending(y => y.Id).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        return new AgentWorkLive(now, lastSignal, rows.Select(x => new AgentWorkSession(
            x.Session.Id, x.Session.IssueKey, x.Session.LinkedBy, x.Session.Folder, x.Session.Steps, x.Session.State, x.Session.Reason, live.Said.GetValueOrDefault(x.Session.Id),
            AsUtc(x.Session.StartedAt)!.Value, AsUtc(x.Session.TurnAt)!.Value, AsUtc(x.Session.LastAt)!.Value, x.Last is null ? null : View(x.Last))).ToList());
    }

    public async Task<IReadOnlyList<AgentWorkEvent>> GetTimelineAsync(string? key, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var rows = await db.AgentEvents.AsNoTracking().Where(x => x.IssueKey == key && key != null && x.Session!.UserId == userId).OrderByDescending(x => x.Id).Take(MaxEvents).ToListAsync(cancellationToken);
        return rows.AsEnumerable().Reverse().Select(View).ToList();
    }

    private static AgentWorkEvent View(AgentEvent x) => new(x.Id, x.AgentSessionId, AsUtc(x.At)!.Value, x.Kind, x.Text, x.Ok, x.DurationMs);

    // SQLite gives the time back without saying that it is UTC.
    private static DateTime? AsUtc(DateTime? value) => value is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null;
}
