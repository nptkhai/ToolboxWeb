namespace ToolboxWeb.Web.Domain;

/// <summary>
/// One AI service the user added in Catalogs > "AI connections" (Services/Ai/AiConnectionService.cs).
/// The key is encrypted (Infrastructure/Ai/AiSecretProtector.cs), never sent back to a page and
/// never part of the data export. Deleted with the account.
/// </summary>
public class AiConnection
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.AiConnectionKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The service's address for OpenAI-compatible servers; null for the provider's own address.</summary>
    public string? BaseUrl { get; set; }

    public string Model { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.AiEfforts"/>, or null to leave it to the model.</summary>
    public string? Effort { get; set; }

    /// <summary>Encrypted; null for a server on this network that asks for no key.</summary>
    public string? ProtectedSecret { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>The first enabled connection is the one features offer.</summary>
    public int SortOrder { get; set; }

    public DateTime? CheckedAt { get; set; }

    /// <summary>What the last check found: "ok" or an <see cref="Infrastructure.Ai.AiErrorKind"/> name; null when never checked.</summary>
    public string? CheckResult { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
