using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;
using ToolboxWeb.Web.ViewModels;

namespace ToolboxWeb.Tests;

/// <summary>Files and comments of an issue: which files the browser may show, and what becomes of what is written.</summary>
public sealed class JiraIssueTests
{
    private const string Key = "HUFI-235";

    private readonly Log _log = new();
    private readonly FakeJiraClient _jira = new("https://jira.test", "an");
    private readonly JiraIssueService _service;
    private readonly JiraSession _session;

    public JiraIssueTests()
    {
        _service = new JiraIssueService(_log, new TestTexts<SharedResource>(), NullLogger<JiraIssueService>.Instance, [TimeSpan.Zero]);
        _session = new JiraSession { BaseUrl = "https://jira.test", Client = _jira };
    }

    [Theory]
    [InlineData("image/png", "a.png", "image/png")]
    [InlineData("application/pdf;charset=UTF-8", "a.pdf", "application/pdf")]
    [InlineData("application/octet-stream", "clip.MP4", "video/mp4")]
    [InlineData("", "a.jpg", "image/jpeg")]
    public void Pictures_pdfs_and_media_are_shown(string type, string name, string shown) => Assert.Equal(shown, JiraFileTypes.Inline(type, name));

    [Theory]
    [InlineData("text/html", "page.html")]
    [InlineData("text/html", "picture.png")]
    [InlineData("application/octet-stream", "page.html")]
    [InlineData("application/xhtml+xml", "a.xhtml")]
    [InlineData("text/xml", "a.svg")]
    [InlineData("application/javascript", "a.js")]
    [InlineData("application/octet-stream", "setup.exe")]
    public void Everything_else_is_a_download(string type, string name) => Assert.Null(JiraFileTypes.Inline(type, name));

    [Theory]
    [InlineData("123", true)]
    [InlineData("", false)]
    [InlineData("12/../../rest", false)]
    [InlineData("1a", false)]
    [InlineData("1234567890123456789", false)]
    [InlineData("١٢", false)]
    public void A_file_is_asked_for_by_number_only(string id, bool valid) => Assert.Equal(valid, JiraClient.IsAttachmentId(id));

    [Theory]
    [InlineData("báo cáo.xlsx", "báo cáo.xlsx")]
    [InlineData("C:\\tạm\\a.png", "a.png")]
    [InlineData("a\"b\r\nX: y.png", "a_b__X_ y.png")]
    [InlineData("..", "file")]
    [InlineData(null, "file")]
    public void File_names_lose_what_jira_or_a_header_would_trip_over(string? name, string clean) => Assert.Equal(clean, JiraIssueService.CleanName(name));

    [Fact]
    public void A_long_name_keeps_its_ending()
    {
        var clean = JiraIssueService.CleanName(new string('a', 400) + ".docx");
        Assert.Equal(JiraIssueService.MaxNameLength, clean.Length);
        Assert.EndsWith(".docx", clean);
    }

    [Fact]
    public async Task A_comment_is_written_once_and_recorded()
    {
        var result = await _service.CommentAsync(_session, "u", Key, "  Đã xong\r\nCảm ơn ");
        Assert.Equal(JiraWriteResult.Created, result.Outcome);
        Assert.Equal("Đã xong\nCảm ơn", Assert.Single(await _jira.GetOwnCommentsAsync(Key)).Body);
        Assert.Equal("ActivityLog.JiraCommented(HUFI-235)", Assert.Single(_log.Entries));
    }

    [Fact]
    public async Task A_refused_comment_is_told_with_jiras_words()
    {
        var result = await _service.CommentAsync(_session, "u", Key, "x [refuse]");
        Assert.Equal(JiraWriteResult.Failed, result.Outcome);
        Assert.Contains("The sample Jira refuses this.", result.Message);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task A_lost_answer_is_looked_up_in_jira()
    {
        // The same words from before do not count as this one.
        await _service.CommentAsync(_session, "u", Key, "x [lost]");
        var result = await _service.CommentAsync(_session, "u", Key, "x [lost]");
        Assert.Equal(JiraWriteResult.Created, result.Outcome);
        var own = await _jira.GetOwnCommentsAsync(Key);
        Assert.Equal(2, own.Count);
        Assert.Equal(own[1].Id, result.Id);
        Assert.Equal(2, _log.Entries.Count);
    }

    [Fact]
    public async Task No_answer_and_nothing_in_jira_stays_unknown_and_is_not_sent_again()
    {
        var result = await _service.CommentAsync(_session, "u", Key, "x [gone]");
        Assert.Equal(JiraWriteResult.Unknown, result.Outcome);
        Assert.Empty(await _jira.GetOwnCommentsAsync(Key));
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task A_file_is_attached_under_its_clean_name_and_read_back()
    {
        byte[] bytes = [1, 2, 3];
        var result = await _service.AttachAsync(_session, "u", Key, "thư mục/ảnh 1?.png", "image/png", bytes.Length, () => new MemoryStream(bytes));
        Assert.Equal((JiraWriteResult.Created, "ảnh 1_.png"), (result.Outcome, result.Name));
        await using var file = await _jira.OpenAttachmentAsync(result.Id!, false, null);
        Assert.Equal(3, file.Length);
        Assert.Contains((await _jira.GetIssueDetailAsync(Key)).Attachments, x => x.Id == result.Id);
    }

    [Fact]
    public async Task Marks_count_files_and_comments_and_leave_out_my_own_as_news()
    {
        var before = Assert.Single(await _jira.GetMarksAsync([Key]));
        await _service.CommentAsync(_session, "u", Key, "của tôi");
        var after = Assert.Single(await _jira.GetMarksAsync([Key]));
        Assert.Equal(before.Comments + 1, after.Comments);
        Assert.True(after.LastOther < DateTime.Now);
        Assert.Equal((await _jira.GetIssueDetailAsync(Key)).Comments.Last(x => !x.Mine).Created!.Value, after.LastOther!.Value, TimeSpan.FromMinutes(1));
    }

    private sealed class Log : IActivityLogService
    {
        public List<string> Entries { get; } = [];

        public Task LogAsync(string userId, ActivityActionType actionType, ActivityEntityType entityType, string? entityId, string summary)
        {
            Entries.Add(summary);
            return Task.CompletedTask;
        }

        public Task<bool> HasAsync(string userId, ActivityActionType actionType, ActivityEntityType entityType, string entityId) => Task.FromResult(false);
        public Task<IReadOnlyList<ActivityLog>> GetRecentAsync(string userId, int take) => throw new NotSupportedException();
        public Task<ActivityPageViewModel> GetPageAsync(string userId, ActivityEntityType? entityType, int page) => throw new NotSupportedException();
    }
}

/// <summary>How files go to and from Jira, against a small server on this computer that answers as Jira 9 does.</summary>
public sealed class JiraFileTransferTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _address;
    private readonly List<string> _asked = [];
    private volatile bool _signedIn;
    private byte[] _uploaded = [];

    public JiraFileTransferTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        _listener.Prefixes.Add(_address + "/");
        _listener.Start();
        _ = ServeAsync();
    }

    public void Dispose() => _listener.Close();

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                _ = Task.Run(() => AnswerAsync(context));
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
        {
            // Closed by the test.
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        var (request, response) = (context.Request, context.Response);
        var path = request.Url!.AbsolutePath;
        lock (_asked)
        {
            _asked.Add(request.HttpMethod + " " + path);
        }

        async Task Say(string text, string type = "application/json")
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            response.ContentType = type;
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes);
        }

        if (path == "/rest/gadget/1.0/login")
        {
            await Task.Delay(50);
            _signedIn = true;
        }
        else if (path == "/rest/api/2/myself")
        {
            await Say("""{"name":"an"}""");
        }
        else if (path.EndsWith("/attachments", StringComparison.Ordinal))
        {
            using var copy = new MemoryStream();
            await request.InputStream.CopyToAsync(copy);
            _uploaded = copy.ToArray();
            await Say("""[{"id":"7","filename":"x","size":3,"mimeType":"image/png"}]""");
        }
        else if (path.StartsWith("/secure/", StringComparison.Ordinal))
        {
            if (!_signedIn || path.Contains("/404/"))
            {
                response.Redirect(_address + "/login.jsp?permissionViolation=true");
            }
            else if (request.Headers["Range"] == "bytes=0-1")
            {
                response.StatusCode = 206;
                response.Headers["Content-Range"] = "bytes 0-1/5";
                await Say("ab", "video/mp4;charset=UTF-8");
            }
            else
            {
                response.Headers["Content-Disposition"] = "inline; filename*=UTF-8''b%C3%A1o.png;";
                await Say("abcde", "image/png");
            }
        }
        else if (path == "/login.jsp")
        {
            await Say("<html>Sign in</html>", "text/html");
        }

        response.Close();
    }

    private int Count(string request)
    {
        lock (_asked)
        {
            return _asked.Count(x => x == request);
        }
    }

    [Fact]
    public async Task Jiras_sign_in_page_never_passes_for_a_file()
    {
        using var jira = JiraClient.WithToken(_address, "made-up");
        var error = await Assert.ThrowsAsync<JiraApiException>(() => jira.OpenAttachmentAsync("12", false, null));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal(0, Count("GET /login.jsp"));
    }

    [Fact]
    public async Task Many_pictures_after_an_ended_sign_in_renew_it_once()
    {
        using var jira = new JiraClient(_address, "an", "made-up");
        var files = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => jira.OpenAttachmentAsync(i.ToString(), true, null)));
        Assert.All(files, x => Assert.Equal(("image/png", "báo.png", 5L), (x.MimeType, x.Name, x.Length)));
        Assert.Equal(1, Count("POST /rest/gadget/1.0/login"));
    }

    [Fact]
    public async Task A_part_of_a_video_is_passed_on_as_a_part()
    {
        _signedIn = true;
        using var jira = JiraClient.WithToken(_address, "made-up");
        await using var file = await jira.OpenAttachmentAsync("12", false, "bytes=0-1");
        Assert.Equal((206, "bytes 0-1/5", "video/mp4"), (file.StatusCode, file.ContentRange, file.MimeType));
        Assert.Equal("ab", await new StreamReader(file.Content).ReadToEndAsync());
    }

    [Fact]
    public async Task An_uploaded_file_keeps_its_vietnamese_name()
    {
        using var jira = JiraClient.WithToken(_address, "made-up");
        await jira.AddAttachmentAsync("A-1", "Màn hình lỗi.png", "image/png", () => new MemoryStream([1, 2, 3]));
        var sent = Encoding.UTF8.GetString(_uploaded);
        Assert.Contains("form-data; name=\"file\"; filename=\"Màn hình lỗi.png\"", sent);
        Assert.DoesNotContain("=?utf-8?", sent);
        Assert.Contains("Content-Type: image/png", sent);
    }
}
