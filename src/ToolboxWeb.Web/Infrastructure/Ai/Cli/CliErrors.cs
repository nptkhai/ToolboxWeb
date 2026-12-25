using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Ai.Cli;

/// <summary>Sorts what an agent CLI says about a failure into <see cref="AiErrorKind"/>; its words go no further.</summary>
internal static partial class CliErrors
{
    /// <summary>It ended without an answer of its own form, usually because it does not know an option.</summary>
    public static AiException FromExit(CliOutput output) =>
        UnknownOption().IsMatch(output.Error) ? new AiException(AiErrorKind.CliTooOld) : FromMessage(output.Error, null);

    public static AiException FromMessage(string message, int? status)
    {
        if (status is null && Status().Match(message) is { Success: true } match)
        {
            status = int.Parse(match.Groups[1].Value);
        }

        var kind = message switch
        {
            _ when NoModel().IsMatch(message) => AiErrorKind.ModelNotFound,
            _ when status == 401 || SignedOut().IsMatch(message) => AiErrorKind.CliSignedOut,
            _ when status == 429 || LimitReached().IsMatch(message) => AiErrorKind.RateLimited,
            _ when status is { } code => AiException.FromStatus(code, noCredit: false),
            _ when Offline().IsMatch(message) => AiErrorKind.Unreachable,
            _ => AiErrorKind.ServiceError
        };
        return new AiException(kind, status);
    }

    [GeneratedRegex(@"unexpected argument|unknown option|unrecognized (?:option|subcommand)|unknown feature", RegexOptions.IgnoreCase)]
    private static partial Regex UnknownOption();

    // Codex passes the service's JSON on: {"type":"error","status":400,…}.
    [GeneratedRegex(@"""status""\s*:\s*(\d{3})\b")]
    private static partial Regex Status();

    [GeneratedRegex(@"model_not_found|model is not supported|requires a newer version|issue with the selected model", RegexOptions.IgnoreCase)]
    private static partial Regex NoModel();

    [GeneratedRegex(@"not logged in|log ?in again|sign in again|/login|failed to authenticate|authentication_error|invalid api key|refresh token", RegexOptions.IgnoreCase)]
    private static partial Regex SignedOut();

    [GeneratedRegex(@"usage limit|rate.?limit|hit your (?:\w+ )?limit|limit reached|too many requests", RegexOptions.IgnoreCase)]
    private static partial Regex LimitReached();

    [GeneratedRegex(@"error sending request|stream disconnected|connection (?:error|refused|reset)|ENOTFOUND|ECONNREFUSED|ETIMEDOUT|unable to connect", RegexOptions.IgnoreCase)]
    private static partial Regex Offline();
}
