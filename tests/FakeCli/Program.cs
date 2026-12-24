using System.Diagnostics;
using System.Text;
using System.Text.Json;

// Answers as Codex ("exec", "features", "login", "debug") and Claude Code ("-p", "auth") do. The
// model's name says what to play; the answer repeats what arrived, so a test can check it.
Console.OutputEncoding = new UTF8Encoding(false);
Console.InputEncoding = new UTF8Encoding(false);
var isCodex = args[0] == "exec";
switch (args[0])
{
    case "--version":
        Console.WriteLine("fake-cli 1.20.3 (test)");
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
