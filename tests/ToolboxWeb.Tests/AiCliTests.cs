using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;

namespace ToolboxWeb.Tests;

/// <summary>The agent CLIs as real processes: tests/FakeCli plays codex.exe and claude.exe, so no service is called.</summary>
public sealed class AiCliTests
{
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "FakeCli.exe");
    private static readonly AiPrompt Prompt = new("Trả lời \"ngắn\" bằng tiếng Việt.\nDòng hai \\", "Lớp học: 50% & <xong> | \"đã\" $(whoami)\ndòng 2", new JsonObject { ["type"] = "object" });

    private static AiCliPrograms Programs(params string[] files) => new(_ => files.Length == 0 ? [Program] : files);

    private static IAiConnector Connector(string kind, IAiCliPrograms? programs = null) =>
        kind == AiConnectionKinds.CodexCli ? new CodexCliConnector(programs ?? Programs()) : new ClaudeCliConnector(programs ?? Programs());

    private static AiTarget Target(string kind, string model = "big") => new(kind, null, model, "low", null);

    private static async Task<AiErrorKind> FailureAsync(string kind, string model, IAiCliPrograms? programs = null) =>
        (await Assert.ThrowsAsync<AiException>(() => Connector(kind, programs).RunAsync(Target(kind, model), Prompt, default))).Kind;

    [Theory]
    [InlineData(AiConnectionKinds.CodexCli, 300, 40)]
    [InlineData(AiConnectionKinds.ClaudeCli, 60, 5)]
    public async Task Text_arrives_whole_over_standard_input_in_an_empty_folder(string kind, long input, long output)
    {
        var reply = await Connector(kind).RunAsync(Target(kind), Prompt, default);
        Assert.Equal(("big", input, output), (reply.Model, reply.InputTokens, reply.OutputTokens));
        var seen = JsonDocument.Parse(reply.Text).RootElement;
        Assert.Equal(Prompt.Content, seen.GetProperty("input").GetString());
        Assert.Equal(Prompt.System, seen.GetProperty("instructions").GetString());
        Assert.Equal(0, seen.GetProperty("files").GetInt32());
        Assert.False(Directory.Exists(seen.GetProperty("folder").GetString()));
        // Other programs can read a command line.
        Assert.DoesNotContain(seen.GetProperty("args").EnumerateArray(), x => x.GetString()!.Contains("Lớp học"));
    }

    [Fact]
    public async Task Tools_are_turned_off()
    {
        async Task<List<string>> ArgsAsync(string kind) =>
            JsonDocument.Parse((await Connector(kind).RunAsync(Target(kind), Prompt, default)).Text).RootElement.GetProperty("args").EnumerateArray().Select(x => x.GetString()!).ToList();

        var codex = await ArgsAsync(AiConnectionKinds.CodexCli);
        // The ones this version knows and still has; "view_image" was removed from it.
        Assert.Equal(["shell_tool", "hooks"], codex.Where((_, i) => i > 0 && codex[i - 1] == "--disable"));
        Assert.Equal("read-only", codex[codex.IndexOf("--sandbox") + 1]);
        Assert.Contains("--ephemeral", codex);
        Assert.Contains("--ignore-user-config", codex);

        var claude = await ArgsAsync(AiConnectionKinds.ClaudeCli);
        Assert.Equal(string.Empty, claude[claude.IndexOf("--tools") + 1]);
        Assert.Equal(string.Empty, claude[claude.IndexOf("--setting-sources") + 1]);
        Assert.Contains("--strict-mcp-config", claude);
        Assert.Contains("--no-session-persistence", claude);
        Assert.DoesNotContain("--bare", claude);
    }

    [Theory]
    [InlineData("ANTHROPIC_API_KEY", true)]
    [InlineData("anthropic_base_url", true)]
    [InlineData("CLAUDE_CODE_USE_BEDROCK", true)]
    [InlineData("OPENAI_API_KEY", true)]
    [InlineData("CODEX_API_KEY", true)]
    [InlineData("CODEX_HOME", false)]
    [InlineData("CLAUDE_CONFIG_DIR", false)]
    [InlineData("PATH", false)]
    public void Keys_and_addresses_of_the_environment_are_not_passed_on(string name, bool dropped) => Assert.Equal(dropped, CliProcess.IsDropped(name));

    [Theory]
    [InlineData(AiConnectionKinds.CodexCli, "limit", AiErrorKind.RateLimited)]
    [InlineData(AiConnectionKinds.CodexCli, "unknown", AiErrorKind.ModelNotFound)]
    [InlineData(AiConnectionKinds.CodexCli, "old", AiErrorKind.CliTooOld)]
    [InlineData(AiConnectionKinds.ClaudeCli, "old", AiErrorKind.CliTooOld)]
    [InlineData(AiConnectionKinds.ClaudeCli, "signed-out", AiErrorKind.CliSignedOut)]
    public async Task Failures_are_told_apart(string kind, string model, AiErrorKind expected) => Assert.Equal(expected, await FailureAsync(kind, model));

    [Fact]
    public async Task Stops_at_once_when_the_model_reaches_for_a_tool()
    {
        var clock = Stopwatch.StartNew();
        Assert.Equal(AiErrorKind.CliToolUse, await FailureAsync(AiConnectionKinds.CodexCli, "tool"));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Missing_program_is_said()
    {
        Assert.Equal(AiErrorKind.CliMissing, await FailureAsync(AiConnectionKinds.CodexCli, "big", Programs(@"C:\nowhere\codex.exe")));
        var status = await Programs(@"C:\nowhere\x.exe").GetStatusAsync(default);
        Assert.Equal(AiConnectionKinds.Cli, status.Select(x => x.Kind));
        Assert.All(status, x => Assert.Equal((null, null, false), (x.Path, x.Version, x.SignedIn)));
    }

    [Fact]
    public async Task Version_sign_in_and_models_come_from_the_program()
    {
        Assert.All(await Programs().GetStatusAsync(default), x => Assert.Equal((Program, "1.20.3", true), (x.Path, x.Version, x.SignedIn)));
        Assert.Equal([new AiModelInfo("big", "Big")], await Connector(AiConnectionKinds.CodexCli).GetModelsAsync(Target(AiConnectionKinds.CodexCli), default));
        var claude = await Connector(AiConnectionKinds.ClaudeCli).GetModelsAsync(Target(AiConnectionKinds.ClaudeCli, "claude-opus-5-6"), default);
        Assert.Equal(["opus", "sonnet", "haiku", "claude-opus-5-6"], claude.Select(x => x.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"models":{}}""")]
    public void An_unknown_model_list_is_no_list(string text) => Assert.Empty(CodexCliConnector.ReadModels(text));

    [Fact]
    public async Task Cancelling_leaves_no_process_behind()
    {
        var file = Path.Combine(Path.GetTempPath(), "toolkit-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("FAKE_PIDS", file);
        try
        {
            using var cancel = new CancellationTokenSource();
            var run = Connector(AiConnectionKinds.CodexCli).RunAsync(Target(AiConnectionKinds.CodexCli, "slow"), Prompt, cancel.Token);
            var ids = Array.Empty<string>();
            for (var i = 0; i < 300 && ids.Length < 2; i++)
            {
                await Task.Delay(100);
                ids = File.Exists(file) ? (await File.ReadAllTextAsync(file)).Split(' ', StringSplitOptions.RemoveEmptyEntries) : ids;
            }

            Assert.Equal(2, ids.Length);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            foreach (var id in ids.Select(int.Parse))
            {
                Assert.True(await IsGoneAsync(id));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_PIDS", null);
            File.Delete(file);
        }
    }

    private static async Task<bool> IsGoneAsync(int id)
    {
        for (var i = 0; i < 50; i++)
        {
            if (Process.GetProcesses().All(x => x.Id != id))
            {
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }
}
