using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Infrastructure.Sync;

/// <summary>Section <c>Sync</c> of the settings (IIS site and desktop).</summary>
public sealed class SyncOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Lets another computer sync over plain http. Notes and the token can then be read on the way;
    /// passwords are left out. Meant for a site behind a proxy that ends HTTPS.
    /// </summary>
    public bool AllowHttp { get; set; }
}

public static class SyncHeaders
{
    public const string Device = "X-Toolkit-Device";
    public const string Protocol = "X-Toolkit-Sync";
}

/// <summary>Signs a linked desktop in by its token, for <c>/api/sync</c> only. Cookies play no part there.</summary>
public sealed class SyncDeviceAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    ILoggerFactory loggers,
    UrlEncoder encoder,
    AppModeInfo mode,
    IOptionsMonitor<SyncOptions> options,
    ISyncDeviceService devices) : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, loggers, encoder)
{
    public const string SchemeName = "SyncDevice";
    private static readonly object DeviceItem = new();
    private string? _refused;

    /// <summary>The desktop this request came from.</summary>
    public static SyncDevice DeviceOf(HttpContext context) =>
        context.Items[DeviceItem] as SyncDevice ?? throw new InvalidOperationException("The request did not pass the sync sign-in.");

    /// <summary>Nobody between the two ends can read along: HTTPS, or the same computer.</summary>
    public static bool IsPrivate(HttpContext context) =>
        context.Request.IsHttps || (context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote));

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (mode.Mode != AppMode.Server || !options.CurrentValue.Enabled)
        {
            return Refuse(SyncErrors.Off);
        }

        if (!IsPrivate(Context) && !options.CurrentValue.AllowHttp)
        {
            return Refuse(SyncErrors.Insecure);
        }

        if (Request.Headers[SyncHeaders.Protocol] != SyncProtocol.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            return Refuse(SyncErrors.Version);
        }

        const string scheme = "Bearer ";
        var header = Request.Headers.Authorization.ToString();
        var token = header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
        var (device, refused) = await devices.FindAsync(token, Request.Headers[SyncHeaders.Device], Context.RequestAborted);
        if (device is null)
        {
            return Refuse(refused!);
        }

        Context.Items[DeviceItem] = device;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, device.UserId)], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = _refused switch
        {
            SyncErrors.Off => StatusCodes.Status404NotFound,
            SyncErrors.Insecure => StatusCodes.Status403Forbidden,
            SyncErrors.Version => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status401Unauthorized
        };
        return _refused == SyncErrors.Off ? Task.CompletedTask : Response.WriteAsJsonAsync(new { code = _refused ?? SyncErrors.Token });
    }

    private AuthenticateResult Refuse(string code)
    {
        _refused = code;
        return AuthenticateResult.Fail(code);
    }
}
