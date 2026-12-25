using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;

namespace ToolboxWeb.Tests;

/// <summary>The real SDKs against a small server on this computer: what they send and how failures are read.</summary>
public sealed class AiConnectorTests : IDisposable
{
    private const string AnthropicReply = """
        {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[{"type":"thinking","thinking":"","signature":"x"},{"type":"text","text":"{\"hours\":4}"}],
         "stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":12,"output_tokens":7,"cache_read_input_tokens":3,"cache_creation_input_tokens":0}}
        """;

    private const string OpenAiReply = """
        {"id":"c1","object":"chat.completion","created":1,"model":"local-model","choices":[{"index":0,"message":{"role":"assistant","content":"{\"hours\":4}"},"finish_reason":"stop"}],
         "usage":{"prompt_tokens":12,"completion_tokens":7,"total_tokens":19}}
        """;

    private static readonly JsonObject Schema = JsonNode.Parse("""{"type":"object","properties":{"hours":{"type":"number"}},"required":["hours"],"additionalProperties":false}""")!.AsObject();

    private readonly HttpListener _listener = new();
    private readonly string _address;
    private readonly List<(string Path, string? Authorization, JsonElement Body)> _requests = [];
    private (int Status, string Body) _answer = (200, "{}");

    public AiConnectorTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _address = $"http://127.0.0.1:{port}";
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
                var body = await new StreamReader(context.Request.InputStream).ReadToEndAsync();
                lock (_requests)
                {
                    _requests.Add((context.Request.Url!.AbsolutePath, context.Request.Headers["Authorization"],
                        body.Length == 0 ? default : JsonDocument.Parse(body).RootElement));
                }

                context.Response.StatusCode = _answer.Status;
                context.Response.ContentType = _answer.Body.StartsWith('<') ? "text/html" : "application/json";
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(_answer.Body));
                context.Response.Close();
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
        {
            // Closed by the test.
        }
    }

    private AnthropicConnector Anthropic => new() { Address = _address };

    private static AiTarget Claude(string model = "claude-opus-5-6", string? effort = "medium") => new(AiConnectionKinds.Anthropic, null, model, effort, "made-up-key");

    private AiTarget Local(string? effort = null, string? secret = null) => new(AiConnectionKinds.OpenAi, _address + "/v1", "local-model", effort, secret);

    [Fact]
    public async Task Claude_request_and_reply()
    {
        _answer = (200, AnthropicReply);
        var reply = await Anthropic.RunAsync(Claude(), new AiPrompt("Hướng dẫn", "Nội dung", Schema), CancellationToken.None);
        Assert.Equal(new AiReply("{\"hours\":4}", "claude-opus-5-6", 15, 7), reply);

        var sent = Assert.Single(_requests);
        Assert.Equal("/v1/messages", sent.Path);
        Assert.Equal("Bearer made-up-key", sent.Authorization);
        Assert.Equal("Hướng dẫn", sent.Body.GetProperty("system").GetString());
        Assert.Equal("medium", sent.Body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("json_schema", sent.Body.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("default", sent.Body.GetProperty("fallbacks").GetString());
        Assert.False(sent.Body.TryGetProperty("tools", out _));
        Assert.False(sent.Body.TryGetProperty("thinking", out _));
    }

    [Fact]
    public async Task This_computers_settings_do_not_change_where_it_goes_or_who_pays()
    {
        Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN", "somebody-else");
        try
        {
            _answer = (200, AnthropicReply);
            await Anthropic.RunAsync(Claude(), new AiPrompt("a", "b"), CancellationToken.None);
            Assert.Equal("Bearer made-up-key", Assert.Single(_requests).Authorization);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL", null);
            Environment.SetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN", null);
        }
    }

    [Fact]
    public async Task Claude_without_effort_or_schema_sends_neither()
    {
        _answer = (200, AnthropicReply);
        await Anthropic.RunAsync(Claude("claude-haiku-4-5", effort: null), new AiPrompt("a", "b"), CancellationToken.None);
        var body = Assert.Single(_requests).Body;
        Assert.False(body.TryGetProperty("output_config", out _));
        Assert.False(body.TryGetProperty("fallbacks", out _));
    }

    [Theory]
    [InlineData("refusal", AiErrorKind.Refused)]
    [InlineData("max_tokens", AiErrorKind.BadReply)]
    [InlineData("schema_enforcement_failed", AiErrorKind.BadReply)]
    public async Task Claude_stop_reasons(string stop, AiErrorKind expected)
    {
        _answer = (200, AnthropicReply.Replace("end_turn", stop));
        var error = await Assert.ThrowsAsync<AiException>(() => Anthropic.RunAsync(Claude(), new AiPrompt("a", "b"), CancellationToken.None));
        Assert.Equal(expected, error.Kind);
    }

    [Theory]
    [InlineData(401, "invalid x-api-key", AiErrorKind.Unauthorized)]
    [InlineData(403, "no", AiErrorKind.Forbidden)]
    [InlineData(404, "model: x", AiErrorKind.ModelNotFound)]
    [InlineData(400, "Your credit balance is too low to access the API", AiErrorKind.NoCredit)]
    [InlineData(400, "effort is not supported", AiErrorKind.Rejected)]
    public async Task Claude_failures(int status, string message, AiErrorKind expected)
    {
        _answer = (status, $$$"""{"type":"error","error":{"type":"x","message":"{{{message}}}"}}""");
        var error = await Assert.ThrowsAsync<AiException>(() => Anthropic.RunAsync(Claude(), new AiPrompt("a", "b"), CancellationToken.None));
        Assert.Equal((expected, (int?)status), (error.Kind, error.Status));
        Assert.DoesNotContain(message, error.ToString());
    }

    [Fact]
    public async Task Claude_models()
    {
        _answer = (200, """{"data":[{"type":"model","id":"claude-opus-5-6","display_name":"Claude Opus 5.6","created_at":"2026-12-01T00:00:00Z"}],"has_more":false,"first_id":"a","last_id":"a"}""");
        Assert.Equal([new AiModelInfo("claude-opus-5-6", "Claude Opus 5.6")], await Anthropic.GetModelsAsync(Claude(), CancellationToken.None));
    }

    [Fact]
    public async Task Compatible_server_request_and_reply()
    {
        _answer = (200, OpenAiReply);
        var reply = await new OpenAiConnector().RunAsync(Local("high", "made-up-key"), new AiPrompt("Hướng dẫn", "Nội dung", Schema), CancellationToken.None);
        Assert.Equal(new AiReply("{\"hours\":4}", "local-model", 12, 7), reply);
        var sent = Assert.Single(_requests);
        Assert.Equal("/v1/chat/completions", sent.Path);
        Assert.Equal("Bearer made-up-key", sent.Authorization);
        Assert.Equal("high", sent.Body.GetProperty("reasoning_effort").GetString());
        Assert.Equal("json_schema", sent.Body.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal(2, sent.Body.GetProperty("messages").GetArrayLength());
    }

    [Fact]
    public async Task Compatible_server_models_and_no_key()
    {
        _answer = (200, """{"object":"list","data":[{"id":"b","object":"model","created":1,"owned_by":"x"},{"id":"a","object":"model","created":1,"owned_by":"x"}]}""");
        Assert.Equal(["a", "b"], (await new OpenAiConnector().GetModelsAsync(Local(), CancellationToken.None)).Select(x => x.Id));
        Assert.Equal("/v1/models", Assert.Single(_requests).Path);
    }

    [Theory]
    [InlineData(401, """{"error":{"message":"Incorrect API key provided: made-up"}}""", AiErrorKind.Unauthorized)]
    [InlineData(404, "<html>not here</html>", AiErrorKind.ModelNotFound)]
    [InlineData(200, "<html>a web page</html>", AiErrorKind.BadReply)]
    public async Task Compatible_server_failures(int status, string body, AiErrorKind expected)
    {
        _answer = (status, body);
        var error = await Assert.ThrowsAsync<AiException>(() => new OpenAiConnector().GetModelsAsync(Local(), CancellationToken.None));
        Assert.Equal(expected, error.Kind);
        Assert.DoesNotContain("made-up", error.ToString());
    }

    [Fact]
    public async Task Nothing_listening_is_unreachable()
    {
        _listener.Stop();
        Assert.Equal(AiErrorKind.Unreachable, (await Assert.ThrowsAsync<AiException>(() => new OpenAiConnector().GetModelsAsync(Local(), CancellationToken.None))).Kind);
        Assert.Equal(AiErrorKind.Unreachable, (await Assert.ThrowsAsync<AiException>(() => Anthropic.GetModelsAsync(Claude(), CancellationToken.None))).Kind);
    }
}
