using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.Infrastructure.Sync;

public sealed class SyncRemoteFactory(IHttpClientFactory http, IDeviceIdentityService identity, IOptionsMonitor<SyncOptions> options) : ISyncRemoteFactory
{
    public const string HttpClientName = "toolkit-sync";

    public ISyncRemote Open(string serverUrl, string token)
    {
        // Refused before the token leaves this computer, not only by the site.
        if (!Uri.TryCreate(serverUrl.TrimEnd('/') + "/", UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
        {
            throw new SyncRemoteException(SyncErrors.BadCode);
        }

        if (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback && !options.CurrentValue.AllowHttp)
        {
            throw new SyncRemoteException(SyncErrors.Insecure);
        }

        var client = http.CreateClient(HttpClientName);
        client.BaseAddress = address;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add(SyncHeaders.Device, identity.Get().DeviceId);
        client.DefaultRequestHeaders.Add(SyncHeaders.Protocol, SyncProtocol.Version.ToString(CultureInfo.InvariantCulture));
        return new SyncApiClient(client);
    }
}

/// <summary>Calls <c>/api/sync</c> on the IIS site. Every failure becomes a <see cref="SyncRemoteException"/>.</summary>
public sealed class SyncApiClient(HttpClient http) : ISyncRemote
{
    public Task<SyncHello> HelloAsync(SyncHelloRequest request, CancellationToken cancellationToken) =>
        SendAsync<SyncHello>(HttpMethod.Post, "hello", request, cancellationToken);

    public Task<SyncManifest> ManifestAsync(CancellationToken cancellationToken) =>
        SendAsync<SyncManifest>(HttpMethod.Get, "manifest", null, cancellationToken);

    public Task<List<SyncRemoteItem>> ItemsAsync(List<SyncKey> keys, CancellationToken cancellationToken) =>
        SendAsync<List<SyncRemoteItem>>(HttpMethod.Post, "items", keys, cancellationToken);

    public Task<List<SyncApplied>> ApplyAsync(SyncApplyRequest request, CancellationToken cancellationToken) =>
        SendAsync<List<SyncApplied>>(HttpMethod.Post, "apply", request, cancellationToken);

    public Task<SyncFinished> FinishAsync(SyncFinishRequest request, CancellationToken cancellationToken) =>
        SendAsync<SyncFinished>(HttpMethod.Post, "finish", request, cancellationToken);

    public Task<List<SyncAsked>> AskedAsync(CancellationToken cancellationToken) =>
        SendAsync<List<SyncAsked>>(HttpMethod.Get, "requests", null, cancellationToken);

    public Task AnswerAsync(int requestId, SyncAnswer answer, CancellationToken cancellationToken) =>
        SendAsync<object>(HttpMethod.Post, "requests/" + requestId.ToString(CultureInfo.InvariantCulture), answer, cancellationToken, empty: true);

    public Task<List<UserBackupInfo>> BackupsAsync(CancellationToken cancellationToken) =>
        SendAsync<List<UserBackupInfo>>(HttpMethod.Get, "backups", null, cancellationToken);

    public Task<SyncRemoteBackup> BackupAsync(string id, CancellationToken cancellationToken) =>
        SendAsync<SyncRemoteBackup>(HttpMethod.Get, "backups/" + Uri.EscapeDataString(id), null, cancellationToken);

    public Task UnlinkAsync(CancellationToken cancellationToken) =>
        SendAsync<object>(HttpMethod.Delete, "link", null, cancellationToken, empty: true);

    public void Dispose() => http.Dispose();

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken, bool empty = false) where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(method, "api/sync/" + path);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body, body.GetType(), options: SyncProtocol.Json);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new SyncRemoteException(await CodeOfAsync(response, cancellationToken));
            }

            if (empty)
            {
                return null!;
            }

            return await response.Content.ReadFromJsonAsync<T>(SyncProtocol.Json, cancellationToken) ?? throw new SyncRemoteException(SyncErrors.Off);
        }
        catch (HttpRequestException ex)
        {
            throw new SyncRemoteException(SyncErrors.Unreachable, ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The time limit of the client.
            throw new SyncRemoteException(SyncErrors.Unreachable, ex);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            // A page instead of an answer: another site, or a proxy in between.
            throw new SyncRemoteException(ex is IOException ? SyncErrors.Unreachable : SyncErrors.Off, ex);
        }
    }

    private static async Task<string> CodeOfAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.TooManyRequests:
                return SyncErrors.TooMany;
            // The site wants HTTPS; the token is not sent along a redirect.
            case HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect:
                return SyncErrors.Insecure;
        }

        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("code", out var code) && code.GetString() is { Length: > 0 and < 30 } text)
            {
                return text;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not one of our answers.
        }

        return response.StatusCode == HttpStatusCode.NotFound ? SyncErrors.Off : SyncErrors.Failed;
    }
}
