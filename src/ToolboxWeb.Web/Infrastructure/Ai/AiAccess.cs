using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Infrastructure.Security;
using ToolboxWeb.Web.Services;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// Who has AI, and how much of it (docs/AI_PLAN.md): the owner of a desktop, all of it; on the IIS
/// site only the Jira accounts listed in <c>Ai:AllowedJiraUsers</c>, with API keys only; nobody on
/// the web copy, which stores nothing. Asked again on every request, so taking an account off the
/// list works at once.
/// </summary>
public sealed class AiAccess(AppModeInfo mode, IOptionsMonitor<AiOptions> options, ICurrentUserService currentUser)
{
    public bool IsAllowed => mode.IsDesktop || (!mode.IsWeb && AllowedJiraUser.IsListed(options.CurrentValue.AllowedJiraUsers, currentUser));

    /// <summary>
    /// Agent CLIs, reading source folders and the MCP server: they use the sign-ins, the files and
    /// the programs of the computer Toolkit runs on, which only on a desktop are the person's own.
    /// </summary>
    public bool IsLocalAllowed => mode.IsDesktop;

    /// <summary>The kinds of connection that can be added here.</summary>
    public IReadOnlyList<string> Kinds => IsLocalAllowed ? AiConnectionKinds.All : AiConnectionKinds.Remote;

    /// <summary>Whether a connection may name its own address, and which ones; null for any.</summary>
    public IReadOnlyList<string>? Servers => mode.IsDesktop
        ? null
        : options.CurrentValue.AllowedServers.Select(AiEndpoint.Normalize).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Whether a connection of this kind and address (null for the service's own) may be used here.</summary>
    public bool IsTargetAllowed(string kind, string? baseUrl) =>
        Kinds.Contains(kind) && (baseUrl is null || Servers is not { } servers || servers.Contains(baseUrl, StringComparer.Ordinal));

    /// <summary>Whether an API key may arrive with this request.</summary>
    public bool CanTakeKey(HttpContext context) =>
        mode.IsDesktop || context.Request.IsHttps || options.CurrentValue.AllowHttp
        || (context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote));
}

/// <summary>Answers 404 when <see cref="AiAccess"/> denies.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AiAccessRequiredAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<AiAccess>().IsAllowed)
        {
            context.Result = new NotFoundResult();
        }
    }
}

/// <summary>Answers 404 where <see cref="AiAccess.IsLocalAllowed"/> is false.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AiLocalOnlyAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<AiAccess>().IsLocalAllowed)
        {
            context.Result = new NotFoundResult();
        }
    }
}
