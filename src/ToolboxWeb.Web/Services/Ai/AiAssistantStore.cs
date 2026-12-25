using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>Something the assistant read from Jira. Masked, exactly as the model gets it.</summary>
public sealed record AiReadDone(string Tool, string Arguments, string Result, bool IsError);

/// <summary>One question and what became of it.</summary>
public sealed class AiAssistantTurn
{
    /// <summary>Masked.</summary>
    public required string Question { get; init; }
    public List<AiReadDone> Reads { get; } = [];

    /// <summary>How often the model was asked for this question.</summary>
    public int Calls { get; set; }

    /// <summary>Null until it is answered.</summary>
    public string? Answer { get; set; }
}

public sealed class AiConversation
{
    public required string Id { get; init; }
    public required string UserId { get; init; }
    public List<AiAssistantTurn> Turns { get; } = [];

    /// <summary>The one preview that can be sent now.</summary>
    public string? PreviewId { get; set; }

    /// <summary>The connection last used, so a question stays with the service the person picked.</summary>
    public int? ConnectionId { get; set; }

    /// <summary>The blocked projects when Jira was first read for it.</summary>
    public string? Blocked { get; set; }

    /// <summary>One step at a time.</summary>
    public SemaphoreSlim Step { get; } = new(1, 1);
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// The conversations of the Jira assistant, in memory only: what was asked, read and answered is
/// never written to disk. One ends two hours after its last use, or with the app.
/// </summary>
public sealed class AiAssistantStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
    private const int MaxPerUser = 10;

    private readonly ConcurrentDictionary<string, AiConversation> _items = new(StringComparer.Ordinal);

    public AiConversation Start(string userId)
    {
        var now = time.GetUtcNow();
        var gone = _items.Values.Where(x => x.ExpiresAt <= now)
            .Concat(_items.Values.Where(x => x.UserId == userId).OrderByDescending(x => x.ExpiresAt).Skip(MaxPerUser - 1));
        foreach (var old in gone.ToList())
        {
            _items.TryRemove(old.Id, out _);
        }

        var conversation = new AiConversation { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), UserId = userId, ExpiresAt = now + Lifetime };
        _items[conversation.Id] = conversation;
        return conversation;
    }

    /// <summary>Null when there is none, it has ended, or it is somebody else's.</summary>
    public AiConversation? Get(string userId, string? id)
    {
        var now = time.GetUtcNow();
        if (id is null || !_items.TryGetValue(id, out var item) || item.UserId != userId || item.ExpiresAt <= now)
        {
            return null;
        }

        item.ExpiresAt = now + Lifetime;
        return item;
    }

    public void End(string userId, string? id)
    {
        if (Get(userId, id) is { } item)
        {
            _items.TryRemove(item.Id, out _);
        }
    }
}
