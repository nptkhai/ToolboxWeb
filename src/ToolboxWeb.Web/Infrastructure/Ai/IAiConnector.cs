using System.Text.Json.Nodes;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>Where a request goes. The secret is decrypted only to build this, and never logged.</summary>
public sealed record AiTarget(string Kind, string? BaseUrl, string Model, string? Effort, string? Secret)
{
    // A record prints its members: keep the key out of any log line or exception text.
    public override string ToString() => $"{Kind} {Model}";
}

/// <summary>
/// What is sent. <paramref name="Content"/> is data to work on, never instructions: those are in
/// <paramref name="System"/>, written by Toolkit. With a schema the answer is JSON that follows it.
/// The model is given no tools.
/// </summary>
public sealed record AiPrompt(string System, string Content, JsonObject? Schema = null);

public sealed record AiReply(string Text, string Model, long InputTokens, long OutputTokens);

public sealed record AiModelInfo(string Id, string Name);

/// <summary>Talks to one kind of AI service. Every failure is an <see cref="AiException"/>.</summary>
public interface IAiConnector
{
    Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken);

    /// <summary>The models this key may use. Costs nothing, so it is also how a connection is checked.</summary>
    Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken);
}

public interface IAiConnectorFactory
{
    IAiConnector Get(string kind);
}

/// <summary>Why a request failed; the words are in the localization files (Ai.Error.*).</summary>
public enum AiErrorKind
{
    /// <summary>The key is wrong, was revoked, or cannot be read on this computer.</summary>
    Unauthorized,
    Forbidden,

    /// <summary>The account has no credit or reached its own spending limit.</summary>
    NoCredit,
    RateLimited,
    ModelNotFound,

    /// <summary>The service refuses the request: often an effort the model does not take.</summary>
    Rejected,

    /// <summary>The model declined to answer.</summary>
    Refused,

    /// <summary>The answer was cut off or does not have the asked-for form.</summary>
    BadReply,
    Unreachable,
    Timeout,
    ServiceError,

    /// <summary>The agent CLI is not on this computer (Infrastructure/Ai/Cli).</summary>
    CliMissing,
    CliSignedOut,

    /// <summary>It lacks an option Toolkit needs, among them the ones that turn its tools off.</summary>
    CliTooOld,

    /// <summary>The model reached for a tool of the CLI, so Toolkit stopped it.</summary>
    CliToolUse
}

/// <summary>
/// A failed request. It keeps the HTTP status only: a service's own words can repeat part of the
/// key or of what was sent, so they reach neither the page nor the log.
/// </summary>
public sealed class AiException(AiErrorKind kind, int? status = null)
    : Exception($"AI request failed: {kind}{(status is null ? string.Empty : $" (HTTP {status})")}")
{
    public AiErrorKind Kind { get; } = kind;

    public int? Status { get; } = status;

    public static AiErrorKind FromStatus(int status, bool noCredit) => status switch
    {
        _ when noCredit => AiErrorKind.NoCredit,
        401 => AiErrorKind.Unauthorized,
        402 => AiErrorKind.NoCredit,
        403 => AiErrorKind.Forbidden,
        404 => AiErrorKind.ModelNotFound,
        408 or 504 => AiErrorKind.Timeout,
        429 => AiErrorKind.RateLimited,
        >= 500 => AiErrorKind.ServiceError,
        <= 0 => AiErrorKind.Unreachable,
        _ => AiErrorKind.Rejected
    };
}
