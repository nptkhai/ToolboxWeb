using System.Collections.Concurrent;
using System.Globalization;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>What is only true while Toolkit runs: a counter for pages that ask what is new, and the words an agent asks the person with. Those words are never stored.</summary>
public sealed class AgentLive
{
    private long _version = DateTime.UtcNow.Ticks;
    private readonly ConcurrentDictionary<int, long> _signals = new();

    /// <summary>One report at a time: they come from programs that run side by side.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>Session → the question or the command it waits with.</summary>
    public ConcurrentDictionary<int, string> Said { get; } = new();

    /// <summary>Sessions Toolkit started itself: they report through their own way, and their questions are answered here.</summary>
    public ConcurrentDictionary<string, byte> RunSessions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Version => Interlocked.Read(ref _version).ToString("x", CultureInfo.InvariantCulture);

    public DateTime? LastSignalAt { get; private set; }

    /// <summary>When old sessions were last looked for.</summary>
    public DateTime CleanedAt { get; set; }

    /// <summary>A report came; also from a session that is not kept, so the person sees that the connection works.</summary>
    public void Heard()
    {
        LastSignalAt = DateTime.UtcNow;
        Interlocked.Increment(ref _version);
    }

    public long Signal(int session) => _signals.AddOrUpdate(session, 1, (_, count) => count + 1);

    public bool IsLast(int session, long signal) => _signals.TryGetValue(session, out var count) && count == signal;
}

/// <summary>Something the person may want to know while they look at something else.</summary>
/// <param name="Kind">"asking", "permission", "done" or "failed" (Desktop.Agent.*).</param>
/// <param name="Key">The issue, or the session's folder.</param>
/// <param name="Wait">Said only when nothing happened in the session for this long: whoever sits in front of it needs no message.</param>
public sealed record AgentNotice(string Kind, string Key, string? IssueKey, TimeSpan Wait);

public interface IAgentNotifier
{
    void Post(AgentNotice notice, int session, long signal);

    /// <summary>At once, whatever happens next.</summary>
    void Say(AgentNotice notice);
}

/// <summary>Says it with the icon next to the clock.</summary>
public sealed class AgentNotifier(DesktopTray tray, AgentLive live) : IAgentNotifier
{
    public void Post(AgentNotice notice, int session, long signal) => _ = Task.Run(async () =>
    {
        await Task.Delay(notice.Wait);
        if (live.IsLast(session, signal))
        {
            Say(notice);
        }
    });

    public void Say(AgentNotice notice) =>
        tray.Notify("Desktop.Agent." + notice.Kind, notice.Key, "/ai-work.html" + (notice.IssueKey is null ? string.Empty : "?key=" + Uri.EscapeDataString(notice.IssueKey)));
}
