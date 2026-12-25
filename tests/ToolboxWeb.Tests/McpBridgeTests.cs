using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;

namespace ToolboxWeb.Tests;

/// <summary>The bridge Claude Desktop and Codex start, against a small server on this computer in place of Toolkit.</summary>
public sealed class McpBridgeTests
{
    private const string Call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"jira_my_work"}}""";

    private static async Task<List<JsonNode>> RunAsync(Func<Uri?> address, string? token, params string[] lines)
    {
        var output = new StringWriter { NewLine = "\n" };
        await McpBridge.RunAsync(new StringReader(string.Join('\n', lines)), output, address, token);
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => JsonNode.Parse(x)!).ToList();
    }

    private static string TextOf(JsonNode answer) => (string)answer["result"]!["content"]![0]!["text"]!;

    [Fact]
    public async Task Passes_a_request_on_with_the_token_and_the_answer_back()
    {
        using var server = new Server(200, """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"Việc của tôi"}]}}""");
        var answer = Assert.Single(await RunAsync(() => server.Url, "tkm_1", "", """{"jsonrpc":"2.0","method":"notifications/initialized"}""", Call));
        Assert.Equal("Việc của tôi", TextOf(answer));
        var seen = Assert.Single(server.Seen);
        Assert.Equal(("POST", "/mcp", "Bearer tkm_1", null), (seen.Method, seen.Path, seen.Authorization, seen.Origin));
        Assert.Equal("jira_my_work", (string)JsonNode.Parse(seen.Body)!["params"]!["name"]!);
    }

    [Fact]
    public async Task While_toolkit_is_closed_the_app_still_connects_and_is_told_why()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        foreach (var address in new Func<Uri?>[] { () => null, () => new Uri($"http://127.0.0.1:{port}") })
        {
            var answers = await RunAsync(address, "tkm_1", """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{}}""", """{"jsonrpc":"2.0","id":"list","method":"tools/list"}""", Call);
            Assert.Equal(3, answers.Count);
            Assert.NotNull(answers.Single(x => x["id"]!.ToJsonString() == "0")["result"]!["serverInfo"]);
            Assert.Equal(McpTools.All.Count, answers.Single(x => x["id"]!.ToJsonString() == "\"list\"")["result"]!["tools"]!.AsArray().Count);
            var call = answers.Single(x => x["id"]!.ToJsonString() == "1");
            Assert.Equal((McpBridge.Closed, true), (TextOf(call), (bool)call["result"]!["isError"]!));
        }
    }

    [Theory]
    [InlineData(401, """{"message":"Mã truy cập đã bị xóa."}""", "Mã truy cập đã bị xóa.")]
    [InlineData(403, """{"message":"Đang tắt.","error":"Đang tắt.","license":true}""", "Đang tắt.")]
    [InlineData(500, "<html>", "Toolkit did not give a usable answer")]
    [InlineData(200, "{}", "Toolkit did not give a usable answer")]
    public async Task A_refusal_reaches_the_person_through_the_model(int status, string body, string said)
    {
        using var server = new Server(status, body);
        var answer = Assert.Single(await RunAsync(() => server.Url, "tkm_1", Call));
        Assert.StartsWith(said, TextOf(answer));
        Assert.True((bool)answer["result"]!["isError"]!);
    }

    [Fact]
    public async Task Without_a_token_nothing_is_sent()
    {
        using var server = new Server(200, "{}");
        Assert.Contains(McpBridge.TokenVariable, TextOf(Assert.Single(await RunAsync(() => server.Url, null, Call))));
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task A_line_that_is_no_message_does_not_stop_it()
    {
        var answers = await RunAsync(() => null, "tkm_1", "not json", "[]", """{"jsonrpc":"2.0","id":3,"method":"ping"}""");
        Assert.Equal([McpProtocol.ParseError, McpProtocol.InvalidRequest], answers.Where(x => x["error"] is not null).Select(x => (int)x["error"]!["code"]!));
        Assert.NotNull(answers.Single(x => x["id"]?.ToJsonString() == "3")["result"]);
    }

    [Fact]
    public async Task Cancelling_stops_the_request()
    {
        using var server = new Server(200, "{}", wait: TimeSpan.FromSeconds(30));
        var input = new Lines();
        var output = new StringWriter();
        var run = McpBridge.RunAsync(input, output, () => server.Url, "tkm_1");
        input.Add(Call);
        await server.Arrived.WaitAsync(TimeSpan.FromSeconds(10));
        input.Add("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}""");
        input.Add(null);
        await run.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(string.Empty, output.ToString());
    }

    private sealed class Lines : TextReader
    {
        private readonly System.Threading.Channels.Channel<string?> _lines = System.Threading.Channels.Channel.CreateUnbounded<string?>();

        public void Add(string? line) => _lines.Writer.TryWrite(line);

        public override Task<string?> ReadLineAsync() => _lines.Reader.ReadAsync().AsTask();
    }

    private sealed record Request(string Method, string Path, string? Authorization, string? Origin, string Body);

    private sealed class Server : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Server(int status, string body, TimeSpan wait = default)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Url = new Uri($"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}");
            probe.Stop();
            _listener.Prefixes.Add(Url.AbsoluteUri);
            _listener.Start();
            _ = ServeAsync(status, body, wait);
        }

        public Uri Url { get; }
        public List<Request> Seen { get; } = [];
        public Task Arrived => _arrived.Task;

        private async Task ServeAsync(int status, string body, TimeSpan wait)
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                    Seen.Add(new Request(context.Request.HttpMethod, context.Request.Url!.AbsolutePath, context.Request.Headers["Authorization"], context.Request.Headers["Origin"], await reader.ReadToEndAsync()));
                    _arrived.TrySetResult();
                    await Task.Delay(wait);
                    context.Response.StatusCode = status;
                    await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
                    context.Response.Close();
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                // Closed with the test.
            }
        }

        public void Dispose() => _listener.Close();
    }
}
