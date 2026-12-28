using System.Net;
using System.Security.Claims;
using System.Text.Json;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// Takes what Claude Code's hooks send (<see cref="AgentHookSetup"/>). Desktop only, before
/// <see cref="Hosting.DesktopOwnerSignInMiddleware"/>, for the reasons of the MCP gate: a request
/// needs the token of the sender file, must be addressed to this computer, and must not come from a
/// web page. The answer is empty and always the same for an accepted request: Toolkit only listens
/// and never decides anything for the agent.
/// </summary>
public sealed class AgentHookGateMiddleware(RequestDelegate next, ILogger<AgentHookGateMiddleware> logger)
{
    // A tool's result comes along (a file that was read, the output of a build) and is dropped.
    private const long MaxBody = 32_000_000;

    public async Task InvokeAsync(HttpContext context, AgentHookSetup setup, IDeviceOwnerService owners, IAgentSessionService sessions, AgentLive live)
    {
        var request = context.Request;
        if (!request.Path.Equals(AgentHookSetup.Path, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (!HttpMethods.IsPost(request.Method) || request.Headers.ContainsKey("Origin") || !IsThisComputer(request.Host.Host))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!setup.IsMine(request.Headers[AgentHookSetup.TokenHeader]) || owners.OwnerId is not { } owner)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (request.ContentLength is > MaxBody)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        try
        {
            using var body = await JsonDocument.ParseAsync(request.Body, cancellationToken: context.RequestAborted);
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("session_id", out var id) && id.ValueKind == JsonValueKind.String && live.RunSessions.ContainsKey(id.GetString()!))
            {
                // A run of Toolkit has the person's hooks too, but already reports by itself.
                return;
            }

            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner)], "agent-hook"));
            // Kept even when curl gives up waiting.
            await sessions.ReceiveAsync(body.RootElement, CancellationToken.None);
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A report of an AI session could not be kept.");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
    }

    internal static bool IsThisComputer(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
}
