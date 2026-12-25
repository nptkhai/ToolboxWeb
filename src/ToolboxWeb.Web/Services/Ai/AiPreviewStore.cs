using System.Collections.Concurrent;
using System.Security.Cryptography;
using ToolboxWeb.Web.Infrastructure.Ai;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>What a person was shown and may send: already masked.</summary>
public sealed record AiPrepared(string UserId, string Feature, string? IssueKey, AiPrompt Prompt, IReadOnlyDictionary<string, string> Sources, DateTimeOffset ExpiresAt);

/// <summary>
/// Previews waiting to be sent, in memory only and for ten minutes. Sending takes the text from
/// here, so what goes out is what was shown, whatever the page posts.
/// </summary>
public sealed class AiPreviewStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const int MaxPerUser = 50;
    private readonly ConcurrentDictionary<string, AiPrepared> _items = new(StringComparer.Ordinal);

    public string Add(string userId, string feature, string? issueKey, AiPrompt prompt, IReadOnlyDictionary<string, string> sources)
    {
        var now = time.GetUtcNow();
        foreach (var (key, item) in _items)
        {
            if (item.ExpiresAt <= now)
            {
                _items.TryRemove(key, out _);
            }
        }

        foreach (var (key, _) in _items.Where(x => x.Value.UserId == userId).OrderByDescending(x => x.Value.ExpiresAt).Skip(MaxPerUser - 1).ToList())
        {
            _items.TryRemove(key, out _);
        }

        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _items[id] = new AiPrepared(userId, feature, issueKey, prompt, sources, now + Lifetime);
        return id;
    }

    /// <summary>Null when there is none, it is too old, or it is somebody else's. It stays, so a failed request can be tried again.</summary>
    public AiPrepared? Get(string userId, string? id) =>
        id is not null && _items.TryGetValue(id, out var item) && item.UserId == userId && item.ExpiresAt > time.GetUtcNow() ? item : null;
}

/// <summary>How many requests each person has running, to hold them to their own limit.</summary>
public sealed class AiRunGate
{
    private readonly Dictionary<string, int> _running = new(StringComparer.Ordinal);

    public int Running(string userId)
    {
        lock (_running)
        {
            return _running.GetValueOrDefault(userId);
        }
    }

    public bool TryEnter(string userId, int max)
    {
        lock (_running)
        {
            var now = _running.GetValueOrDefault(userId);
            if (now >= max)
            {
                return false;
            }

            _running[userId] = now + 1;
            return true;
        }
    }

    public void Leave(string userId)
    {
        lock (_running)
        {
            var left = _running.GetValueOrDefault(userId) - 1;
            if (left > 0)
            {
                _running[userId] = left;
            }
            else
            {
                _running.Remove(userId);
            }
        }
    }
}
