using System.Diagnostics;
using System.Text;
using System.Text.Json;

// Answers as Codex ("exec", "features", "login", "debug") and Claude Code ("-p", "auth") do. The
// model's name says what to play; the answer repeats what arrived, so a test can check it.
Console.OutputEncoding = new UTF8Encoding(false);
Console.InputEncoding = new UTF8Encoding(false);
var isCodex = args[0] == "exec";
if (args.Contains("--permission-prompt-tool"))
{
    return await PlayRunAsync(args);
}

switch (args[0])
{
    case "--version":
        Console.WriteLine($"fake-cli {Environment.GetEnvironmentVariable("FAKE_VERSION") ?? "1.20.3"} (test)");
        return 0;
    case "login" or "auth":
        return Environment.GetEnvironmentVariable("FAKE_SIGNED_OUT") == "1" ? 1 : 0;
    case "features":
        Console.WriteLine("shell_tool   stable   true\nhooks   stable   true\ncode_mode   under development   false\nview_image   removed   true");
        return 0;
    case "debug":
        Console.WriteLine("""{"models":[{"slug":"big","display_name":"Big","visibility":"list"},{"slug":"secret","visibility":"hide"}]}""");
        return 0;
    case "wait":
        Thread.Sleep(60000);
        return 0;
}

var model = args[Array.IndexOf(args, isCodex ? "-m" : "--model") + 1];
if (model == "old")
{
    Console.Error.WriteLine("error: unexpected argument '--ephemeral' found");
    return 2;
}

if (model == "slow")
{
    // With a child of its own, as the real ones have.
    using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "wait") { UseShellExecute = false })!;
    File.WriteAllText(Environment.GetEnvironmentVariable("FAKE_PIDS")!, $"{Environment.ProcessId} {child.Id}");
    Thread.Sleep(60000);
}

var input = Console.In.ReadToEnd();
var instructions = isCodex
    ? File.ReadAllText(JsonSerializer.Deserialize<string>(args.First(x => x.StartsWith("model_instructions_file=")).Split('=', 2)[1])!)
    : args[Array.IndexOf(args, "--system-prompt") + 1];
var seen = JsonSerializer.Serialize(new
{
    input,
    instructions,
    args,
    folder = Environment.CurrentDirectory,
    files = Directory.GetFileSystemEntries(".").Length,
    environment = Environment.GetEnvironmentVariables().Keys.Cast<string>().ToArray()
});

if (isCodex)
{
    Say(new { type = "thread.started", thread_id = "x" });
    Say(new { type = "item.completed", item = new { type = "error", message = "Code Mode is unavailable" } });
    if (model == "limit")
    {
        Say(new { type = "turn.failed", error = new { message = "You've hit your usage limit." } });
        return 1;
    }

    if (model == "unknown")
    {
        Say(new { type = "error", message = """{"type":"error","status":400,"error":{"code":"model_not_found"}}""" });
        return 1;
    }

    if (model == "tool")
    {
        Say(new { type = "item.started", item = new { type = "command_execution", command = "dir" } });
        Thread.Sleep(60000);
    }

    Say(new { type = "item.completed", item = new { type = "agent_message", text = "a remark" } });
    Say(new { type = "item.completed", item = new { type = "agent_message", text = seen } });
    Say(new { type = "turn.completed", usage = new { input_tokens = 300, cached_input_tokens = 100, output_tokens = 40 } });
    return 0;
}

if (model == "signed-out")
{
    Say(new { type = "result", is_error = true, api_error_status = (int?)null, result = "Failed to authenticate: OAuth session expired" });
    return 1;
}

Say(new { type = "result", is_error = false, result = "text", structured_output = args.Contains("--json-schema") ? JsonDocument.Parse(seen).RootElement : (JsonElement?)null, usage = new { input_tokens = 10, cache_creation_input_tokens = 20, cache_read_input_tokens = 30, output_tokens = 5 } });
return 0;

static void Say(object value) => Console.WriteLine(JsonSerializer.Serialize(value));

// A run that Toolkit started (AgentRunProgram): does what FAKE_RUN lists, and asks before each step
// as Claude Code does: the guard first, then the tool that answers for the person. A step is
// { "tool": …, "input": {…}, "writes": path, "text": … }; "sleep" waits, "limit" ends with a usage limit.
// FAKE_RUN is the list, or an object with a list per issue key (the UI checks run several).
static async Task<int> PlayRunAsync(string[] args)
{
    string After(string name) => args[Array.IndexOf(args, name) + 1];
    using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    var settings = JsonDocument.Parse(File.ReadAllText(After("--settings"))).RootElement;
    var server = JsonDocument.Parse(File.ReadAllText(After("--mcp-config"))).RootElement.GetProperty("mcpServers").EnumerateObject().Single();
    var session = After("--session-id");
    var prompt = Console.In.ReadToEnd();
    async Task<(int Status, JsonElement Body)> PostAsync(JsonElement target, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, target.GetProperty("url").GetString()) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        foreach (var header in target.GetProperty("headers").EnumerateObject())
        {
            request.Headers.Add(header.Name, header.Value.GetString());
        }

        try
        {
            using var answer = await client.SendAsync(request);
            var text = await answer.Content.ReadAsStringAsync();
            return ((int)answer.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement);
        }
        catch (HttpRequestException)
        {
            return (0, default);
        }
    }

    JsonElement Hook(string name) => settings.GetProperty("hooks").GetProperty(name)[0].GetProperty("hooks")[0];
    Task<(int Status, JsonElement Body)> TellAsync(string name, object more) => PostAsync(Hook(name), more);
    var status = (await PostAsync(server.Value, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = "2025-06-18" } })).Status;
    Say(new { type = "system", subtype = "init", mcp_servers = new[] { new { name = server.Name, status = status == 200 ? "connected" : "failed" } } });
    var folder = Environment.CurrentDirectory;
    await TellAsync("UserPromptSubmit", new { session_id = session, cwd = folder, hook_event_name = "UserPromptSubmit", prompt });
    var said = new List<string> { prompt };
    var number = 0;
    var play = JsonDocument.Parse(Environment.GetEnvironmentVariable("FAKE_RUN") ?? "[]").RootElement;
    if (play.ValueKind == JsonValueKind.Object)
    {
        play = play.EnumerateObject().Where(x => prompt.Contains(x.Name + " ", StringComparison.Ordinal)).Select(x => x.Value).FirstOrDefault(JsonDocument.Parse("[]").RootElement);
    }

    foreach (var step in play.EnumerateArray())
    {
        var tool = step.GetProperty("tool").GetString()!;
        if (tool == "sleep")
        {
            Say(new { type = "assistant", message = new { content = new[] { new { type = "text", text = "sleeping" } } } });
            Thread.Sleep(60000);
        }

        if (tool == "limit")
        {
            Say(new { type = "result", subtype = "success", is_error = true, result = "You've hit your session limit · resets 7pm" });
            return 1;
        }

        var input = step.GetProperty("input");
        var id = $"t{++number}";
        // "role": the sub-agent that makes the call.
        var role = step.TryGetProperty("role", out var named) ? named.GetString() : null;
        var guard = await PostAsync(Hook("PreToolUse"), new { session_id = session, cwd = folder, hook_event_name = "PreToolUse", tool_name = tool, tool_input = input, tool_use_id = id, agent_type = role });
        var decision = guard.Status != 200 ? "block" : guard.Body.ValueKind == JsonValueKind.Object ? guard.Body.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString()! : "";
        if (decision == "ask" || tool == "AskUserQuestion")
        {
            var answer = await PostAsync(server.Value, new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = After("--permission-prompt-tool").Split("__")[^1], arguments = new { tool_name = tool, input, tool_use_id = id } } });
            var given = JsonDocument.Parse(answer.Body.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
            decision = given.GetProperty("behavior").GetString()!;
            if (decision == "allow" && given.GetProperty("updatedInput").TryGetProperty("answers", out var answers))
            {
                decision += " " + answers.GetRawText();
            }
        }

        said.Add($"{tool}: {decision}");
        if (decision is not ("deny" or "block"))
        {
            if (step.TryGetProperty("writes", out var path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path.GetString()!)!);
                File.WriteAllText(path.GetString()!, step.GetProperty("text").GetString());
            }

            await TellAsync("PostToolUse", new { session_id = session, cwd = folder, hook_event_name = "PostToolUse", tool_name = tool, tool_input = input, tool_use_id = id, duration_ms = 5 });
        }
    }

    await TellAsync("Stop", new { session_id = session, cwd = folder, hook_event_name = "Stop", background_tasks = Array.Empty<object>() });
    Say(new { type = "result", subtype = "success", is_error = false, total_cost_usd = 0.25, result = string.Join('\n', said) });
    return 0;
}
