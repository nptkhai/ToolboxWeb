using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Infrastructure.Sync;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Tests;

/// <summary>Who gets into <c>/api/sync</c> (SyncDeviceAuthentication).</summary>
public sealed class SyncSignInTests : IDisposable
{
    private readonly SyncCopy _site = new("Server");

    public void Dispose() => _site.Dispose();

    private async Task<(int Status, string? Code)> AskAsync(string token, string from = "127.0.0.1", bool https = false, string protocol = "1", string mode = "Server", SyncOptions? options = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(from);
        context.Request.Scheme = https ? "https" : "http";
        context.Request.Headers.Authorization = "Bearer " + token;
        context.Request.Headers[SyncHeaders.Device] = "device-1";
        context.Request.Headers[SyncHeaders.Protocol] = protocol;
        var body = new MemoryStream();
        context.Response.Body = body;
        var handler = new SyncDeviceAuthentication(new Fixed<AuthenticationSchemeOptions>(new()), NullLoggerFactory.Instance, UrlEncoder.Default, TestAccess.Mode(mode), new Fixed<SyncOptions>(options ?? new()), _site.Devices);
        await handler.InitializeAsync(new AuthenticationScheme(SyncDeviceAuthentication.SchemeName, null, typeof(SyncDeviceAuthentication)), context);
        if ((await handler.AuthenticateAsync()).Succeeded)
        {
            Assert.Equal("an", SyncDeviceAuthentication.DeviceOf(context).UserId);
            return (200, null);
        }

        await handler.ChallengeAsync(null);
        var text = Encoding.UTF8.GetString(body.ToArray());
        return (context.Response.StatusCode, text.Length == 0 ? null : JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }

    private async Task<string> TokenAsync() => SyncLinkCode.Read(await _site.Devices.AddAsync("an", "", "http://localhost"))!.Value.Token;

    [Fact]
    public async Task Another_computer_needs_https()
    {
        var token = await TokenAsync();
        Assert.Equal((403, SyncErrors.Insecure), await AskAsync(token, from: "192.168.40.20"));
        // Refused before the token is looked at: it still belongs to nobody.
        Assert.False((await _site.Devices.ListAsync("an")).Single().Connected);
        Assert.Equal((200, null), await AskAsync(token, from: "192.168.40.20", https: true));
        Assert.Equal((200, null), await AskAsync(token, from: "::1"));
        Assert.Equal((200, null), await AskAsync(token, from: "192.168.40.20", options: new SyncOptions { AllowHttp = true }));
    }

    [Fact]
    public async Task Everything_else_is_refused_with_a_reason()
    {
        var token = await TokenAsync();
        Assert.Equal((401, SyncErrors.Token), await AskAsync("tks_wrong"));
        Assert.Equal((409, SyncErrors.Version), await AskAsync(token, protocol: "2"));
        Assert.Equal((404, null), await AskAsync(token, mode: "Desktop"));
        Assert.Equal((404, null), await AskAsync(token, mode: "Web"));
        Assert.Equal((404, null), await AskAsync(token, options: new SyncOptions { Enabled = false }));
    }

    private sealed class Fixed<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
