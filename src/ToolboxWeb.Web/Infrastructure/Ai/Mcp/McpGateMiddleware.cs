using System.Net;
using System.Security.Claims;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Ai.Mcp;

namespace ToolboxWeb.Web.Infrastructure.Ai.Mcp;

/// <summary>Marks the MCP endpoint, so every request that is routed there passes <see cref="McpGateMiddleware"/>.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class McpEndpointAttribute : Attribute
{
}

public static class McpEndpoint
{
    public const string Path = "/mcp";
}

/// <summary>The AI app a request came from; set by the gate only, so the endpoint can tell that the gate was there.</summary>
public sealed class McpCaller
{
    public int ClientId { get; set; }
}

/// <summary>
/// Desktop only, before <see cref="Hosting.DesktopOwnerSignInMiddleware"/>: that one signs in every
/// request of this computer as the owner, which for MCP would let any program, or a web page in
/// the browser, read Jira. So a request needs a token given out in Toolkit, must be addressed to
/// this computer by name, and must not come from a web page at all (browsers send Origin).
/// </summary>
public sealed class McpGateMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        IMcpAccessService access,
        IAiConnectionService connections,
        IDeviceOwnerService owners,
        McpCaller caller,
        IStringLocalizer<SharedResource> localizer)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<McpEndpointAttribute>() is null)
        {
            await next(context);
            return;
        }

        if (!IsThisComputer(context.Request.Host.Host) || context.Request.Headers.ContainsKey("Origin"))
        {
            await RefuseAsync(context, StatusCodes.Status403Forbidden, localizer["Ai.Mcp.Refused.Web"].Value);
            return;
        }

        var client = await access.FindByTokenAsync(TokenOf(context.Request), context.RequestAborted);
        if (client is null || client.UserId != owners.OwnerId)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await RefuseAsync(context, StatusCodes.Status401Unauthorized, localizer["Ai.Mcp.Refused.Token"].Value);
            return;
        }

        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, client.UserId)], "mcp"));
        var rules = await connections.GetRulesAsync(context.RequestAborted);
        if (!rules.Enabled || !rules.Mcp.Enabled)
        {
            await RefuseAsync(context, StatusCodes.Status403Forbidden, localizer["Ai.Mcp.Refused.Off"].Value);
            return;
        }

        caller.ClientId = client.Id;
        await next(context);
    }

    private static string? TokenOf(HttpRequest request)
    {
        const string scheme = "Bearer ";
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
    }

    // A web site can point its own name at 127.0.0.1; the Host header still carries that name.
    private static bool IsThisComputer(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { message });
    }
}
