using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Ai.Mcp;

/// <summary>
/// <c>ToolboxWeb.Web.exe --mcp "data folder"</c>: what Claude Desktop and Codex start. They speak MCP
/// over standard input and output; this passes each message to the running Toolkit's /mcp and
/// writes back the answer. It opens no database and holds nothing itself. The address is read from
/// the data folder each time, so another port or a restarted Toolkit needs no new configuration.
/// <para>
/// While Toolkit is closed the app still gets its list of tools (it asks only once, when it
/// starts), and using one says to open Toolkit.
/// </para>
/// </summary>
public static class McpBridge
{
    public const string Switch = "--mcp";
    public const string TokenVariable = "TOOLKIT_MCP_TOKEN";

    internal const string Closed = "Toolkit is not open on this computer. Ask the user to open Toolkit, then try again.";
    private const string NoToken = $"The configuration of this app has no {TokenVariable}. Ask the user to add this app again in Toolkit: Catalogs > AI connections.";
    private const string Unusable = "Toolkit did not give a usable answer. Ask the user to look at Toolkit, then try again.";

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan LastAnswers = TimeSpan.FromSeconds(10);

    /// <summary>True when the process was started as the bridge, and has finished. Comes before everything else in Program.cs: nothing else may write to standard output.</summary>
    public static async Task<bool> TryRunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] != Switch)
        {
            return false;
        }

        var utf8 = new UTF8Encoding(false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        await using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n", AutoFlush = true };
        var dataRoot = args.Length > 1 ? args[1] : AppModeInfo.DefaultDataRoot();
        await RunAsync(input, output, () => DesktopHost.RunningAddress(dataRoot), Environment.GetEnvironmentVariable(TokenVariable));
        return true;
    }

    internal static async Task RunAsync(TextReader input, TextWriter output, Func<Uri?> address, string? token)
    {
        // No proxy and no redirects: the token goes to this computer only.
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false }) { Timeout = Limit };
        using var writing = new SemaphoreSlim(1, 1);
        var running = new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
        var tasks = new ConcurrentDictionary<Task, byte>();

        async Task WriteAsync(JsonNode message)
        {
            await writing.WaitAsync();
            try
            {
                await output.WriteLineAsync(McpProtocol.Write(message));
            }
            finally
            {
                writing.Release();
            }
        }

        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonNode? message;
            try
            {
                message = JsonNode.Parse(line);
            }
            catch (JsonException)
            {
                await WriteAsync(McpProtocol.Error(null, McpProtocol.ParseError, "Not JSON."));
                continue;
            }

            if (message is JsonObject request && McpProtocol.IdOf(request) is { } id && request.ContainsKey("method"))
            {
                var cancel = new CancellationTokenSource();
                var key = id.ToJsonString();
                running[key] = cancel;
                var task = Task.Run(async () =>
                {
                    try
                    {
                        if (await AskAsync(http, address, token, request, cancel.Token) is { } answer)
                        {
                            await WriteAsync(answer);
                        }
                    }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                    {
                        // Cancelled by the app: it expects no answer.
                    }
                    finally
                    {
                        running.TryRemove(KeyValuePair.Create(key, cancel));
                    }
                });
                tasks[task] = 0;
                _ = task.ContinueWith(x => tasks.TryRemove(x, out _), TaskScheduler.Default);
            }
            else if (message is JsonObject { } told && told["method"] is JsonValue method && method.TryGetValue<string>(out var name) && name == "notifications/cancelled")
            {
                if (told["params"]?["requestId"]?.ToJsonString() is { } cancelled && running.TryGetValue(cancelled, out var source))
                {
                    await source.CancelAsync();
                }
            }
            else if (await McpProtocol.HandleAsync(message, new Reason(string.Empty), default) is { } refusal)
            {
                await WriteAsync(refusal);
            }
        }

        // The app closed the input: the last answers may still be on their way.
        await Task.WhenAny(Task.WhenAll(tasks.Keys), Task.Delay(LastAnswers));
    }

    private static async Task<JsonObject?> AskAsync(HttpClient http, Func<Uri?> address, string? token, JsonObject request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return await McpProtocol.HandleAsync(request, new Reason(NoToken), cancellationToken);
        }

        string why;
        try
        {
            if (address() is not { } url)
            {
                return await McpProtocol.HandleAsync(request, new Reason(Closed), cancellationToken);
            }

            using var post = new HttpRequestMessage(HttpMethod.Post, new Uri(url, McpEndpoint.Path))
            {
                Content = new StringContent(McpProtocol.Write(request), Encoding.UTF8, "application/json")
            };
            post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            post.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(post, cancellationToken);
            var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)) as JsonObject;
            if (response.StatusCode == HttpStatusCode.OK && answer?["jsonrpc"] is not null)
            {
                return answer;
            }

            // The gate and the license check say why in "message".
            why = answer?["message"] is JsonValue text && text.TryGetValue<string>(out var said) ? said : Unusable;
        }
        catch (HttpRequestException)
        {
            why = Closed;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            why = Unusable;
        }

        return await McpProtocol.HandleAsync(request, new Reason(why), cancellationToken);
    }

    /// <summary>Lists every tool, and answers each use with why it cannot be done now.</summary>
    private sealed class Reason(string text) : IMcpToolHost
    {
        public Task<IReadOnlyList<McpTool>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(McpTools.All);

        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken) => Task.FromResult(new McpToolResult(text, IsError: true));
    }
}
