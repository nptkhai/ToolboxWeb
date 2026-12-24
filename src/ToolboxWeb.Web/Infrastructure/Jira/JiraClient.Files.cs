using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Files and comments of an issue. Jira serves a file at /secure/attachment/{id}/{any name}, not under
// /rest: without a sign-in, a permission or the file itself it answers 302 to its sign-in page, never
// 401 or 404, so redirects are not followed here. A page must never pass for a file.
public sealed partial class JiraClient
{
    private static readonly TimeSpan FileAnswerTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _renewLock = new(1, 1);
    private HttpClient? _files;
    private long _renewals;

    // The same sign-in as the other requests, but the bytes come as they are (a part of a compressed
    // answer is no part of the file) and a long download is not cut off after a minute.
    private HttpClient Files => LazyInitializer.EnsureInitialized(ref _files, () =>
    {
        var client = new HttpClient(new HttpClientHandler
        {
            CookieContainer = _cookies,
            UseCookies = true,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        if (_token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        }

        return client;
    })!;

    public async Task<JiraFileContent> OpenAttachmentAsync(string id, bool thumbnail, string? range, CancellationToken cancellationToken = default)
    {
        if (!IsAttachmentId(id))
        {
            throw new JiraApiException(HttpStatusCode.NotFound, string.Empty);
        }

        // Jira finds the file by its number; the name in the address can be anything.
        var path = "/secure/" + (thumbnail ? "thumbnail/" : "attachment/") + id + "/file";
        var renewals = Interlocked.Read(ref _renewals);
        var response = await SendFileRequestAsync(path, range, cancellationToken);
        if (IsElsewhere(response) && _token is null)
        {
            response.Dispose();
            await RenewSignInAsync(renewals, cancellationToken);
            response = await SendFileRequestAsync(path, range, cancellationToken);
        }

        if (IsElsewhere(response))
        {
            response.Dispose();
            throw new JiraApiException(HttpStatusCode.NotFound, string.Empty);
        }

        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new JiraApiException(status, string.Empty);
        }

        var headers = response.Content.Headers;
        return new JiraFileContent(await response.Content.ReadAsStreamAsync(cancellationToken), response)
        {
            StatusCode = (int)response.StatusCode,
            MimeType = headers.ContentType?.MediaType ?? string.Empty,
            Name = FileNameOf(headers) ?? id,
            Length = headers.ContentLength,
            ContentRange = headers.ContentRange?.ToString()
        };
    }

    public static bool IsAttachmentId(string? id) => id is { Length: > 0 and <= 18 } && id.All(char.IsAsciiDigit);

    private static bool IsElsewhere(HttpResponseMessage response) =>
        (int)response.StatusCode is >= 300 and < 400 && response.StatusCode != HttpStatusCode.NotModified
        || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    private async Task<HttpResponseMessage> SendFileRequestAsync(string path, string? range, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(path));
        if (!string.IsNullOrEmpty(range))
        {
            request.Headers.TryAddWithoutValidation("Range", range);
        }

        // Only the wait for an answer is limited, not the time the file takes.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(FileAnswerTimeout);
        return await Files.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
    }

    // A page asks for many small pictures at once: when the sign-in has ended, one of them renews it for all.
    private async Task RenewSignInAsync(long seen, CancellationToken cancellationToken)
    {
        await _renewLock.WaitAsync(cancellationToken);
        try
        {
            if (Interlocked.Read(ref _renewals) == seen)
            {
                await LoginAsync(cancellationToken);
                Interlocked.Increment(ref _renewals);
            }
        }
        finally
        {
            _renewLock.Release();
        }
    }

    // Jira ends this header with a ";" ("inline; filename*=UTF-8''a.png;"), which .NET takes for a broken one.
    private static string? FileNameOf(HttpContentHeaders headers)
    {
        var raw = headers.NonValidated.TryGetValues("Content-Disposition", out var values) ? values.ToString() : string.Empty;
        var name = ContentDispositionHeaderValue.TryParse(raw.TrimEnd(' ', ';'), out var parsed) ? parsed.FileNameStar ?? parsed.FileName : null;
        name = name?.Trim().Trim('"');
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static List<JiraAttachment> ReadAttachments(JsonElement fields) =>
        fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty("attachment", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(MapAttachment).Where(x => IsAttachmentId(x.Id)).OrderBy(x => x.Created).ToList()
            : [];

    private static JiraAttachment MapAttachment(JsonElement item) => new(
        ReadString(item, "id") ?? string.Empty,
        ReadString(item, "filename") ?? string.Empty,
        ReadLong(item, "size") ?? 0,
        ReadString(item, "mimeType") ?? string.Empty,
        item.TryGetProperty("author", out var author) ? ReadString(author, "displayName") ?? ReadString(author, "name") ?? string.Empty : string.Empty,
        ParseJiraDate(ReadString(item, "created")),
        !string.IsNullOrEmpty(ReadString(item, "thumbnail")));

    private static bool IsBy(JsonElement item, string accountName) =>
        item.TryGetProperty("author", out var author) && string.Equals(ReadString(author, "name"), accountName, StringComparison.OrdinalIgnoreCase);

    // Jira sends every comment in full, there is no field with their number only. That makes a search
    // several times slower, so the lists ask for it after they are shown, and for the rows they need.
    public async Task<List<JiraIssueMark>> GetMarksAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        var me = await GetMyNameAsync(cancellationToken);
        using var doc = JsonDocument.Parse(await PostSearchAsync(
            "key in (" + string.Join(", ", issueKeys) + ")", 0, issueKeys.Count, "comment,attachment", strict: false, cancellationToken));
        return Items(doc.RootElement, "issues")
            .Select(issue =>
            {
                var fields = issue.TryGetProperty("fields", out var f) ? f : default;
                var comment = fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty("comment", out var c) ? c : default;
                var comments = Items(comment, "comments").ToList();
                return new JiraIssueMark(
                    ReadString(issue, "key") ?? string.Empty,
                    (int)(ReadLong(comment, "total") ?? comments.Count),
                    ReadAttachments(fields).Count,
                    comments.Where(x => !IsBy(x, me)).Select(x => ParseJiraDate(ReadString(x, "created"))).Max());
            })
            .ToList();
    }

    public async Task<JiraWriteRights> GetWriteRightsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var rightsTask = GetStringAsync("/rest/api/2/mypermissions?issueKey=" + Uri.EscapeDataString(issueKey), cancellationToken);
        var limitTask = GetStringAsync("/rest/api/2/attachment/meta", cancellationToken);
        await Task.WhenAll(rightsTask, limitTask);
        using var rights = JsonDocument.Parse(rightsTask.Result);
        using var limit = JsonDocument.Parse(limitTask.Result);
        bool Has(string name) => rights.RootElement.TryGetProperty("permissions", out var all) && all.TryGetProperty(name, out var one)
            && one.TryGetProperty("havePermission", out var has) && has.ValueKind == JsonValueKind.True;
        var enabled = limit.RootElement.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.True;
        return new JiraWriteRights(Has("ADD_COMMENTS"), enabled && Has("CREATE_ATTACHMENTS"), ReadLong(limit.RootElement, "uploadLimit") ?? long.MaxValue);
    }

    public async Task<List<JiraOwnComment>> GetOwnCommentsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var me = await GetMyNameAsync(cancellationToken);
        using var doc = JsonDocument.Parse(await GetStringAsync("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "/comment", cancellationToken));
        return Items(doc.RootElement, "comments")
            .Where(x => IsBy(x, me))
            .Select(x => new JiraOwnComment(ReadString(x, "id") ?? string.Empty, ReadString(x, "body") ?? string.Empty))
            .ToList();
    }

    public async Task<List<JiraAttachment>> GetOwnAttachmentsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var me = await GetMyNameAsync(cancellationToken);
        using var doc = JsonDocument.Parse(await GetStringAsync("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "?fields=attachment", cancellationToken));
        var fields = doc.RootElement.TryGetProperty("fields", out var f) ? f : default;
        return Items(fields, "attachment").Where(x => IsBy(x, me)).Select(MapAttachment).ToList();
    }

    public async Task<string> AddCommentAsync(string issueKey, string body, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { ["body"] = body });
        using var doc = JsonDocument.Parse(await ReadSuccessAsync(await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "/comment"))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }, cancellationToken)));
        return ReadString(doc.RootElement, "id") ?? string.Empty;
    }

    public async Task<JiraAttachment> AddAttachmentAsync(string issueKey, string name, string mimeType, Func<Stream> open, CancellationToken cancellationToken = default)
    {
        HttpRequestMessage Create()
        {
            var file = new StreamContent(open());
            file.Headers.ContentType = MediaTypeHeaderValue.TryParse(mimeType, out var type) ? type : new MediaTypeHeaderValue("application/octet-stream");
            // The name as a browser sends it, in plain UTF-8: .NET would write "=?utf-8?B?…?=", which
            // Jira keeps as the file's name. Part headers go out as Latin-1, one byte per character.
            file.Headers.TryAddWithoutValidation(
                "Content-Disposition",
                "form-data; name=\"file\"; filename=\"" + Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(name)) + "\"");
            var request = new HttpRequestMessage(HttpMethod.Post, Url("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "/attachments"))
            {
                Content = new MultipartContent("form-data", "toolkit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)) { file }
            };
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(UploadTimeout);
        var renewals = Interlocked.Read(ref _renewals);
        using var first = Create();
        var response = await Files.SendAsync(first, limit.Token);
        if (response.StatusCode == HttpStatusCode.Unauthorized && _token is null)
        {
            // Refused before anything was read, so it can be sent again.
            response.Dispose();
            await RenewSignInAsync(renewals, limit.Token);
            using var second = Create();
            response = await Files.SendAsync(second, limit.Token);
        }

        using var doc = JsonDocument.Parse(await ReadSuccessAsync(response));
        return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
            ? MapAttachment(doc.RootElement[0])
            : throw new InvalidOperationException("Jira did not name the file it was given.");
    }
}
