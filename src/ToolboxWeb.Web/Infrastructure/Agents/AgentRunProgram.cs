using System.Globalization;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>The Claude Code a run uses.</summary>
/// <param name="Path">Null when none was found.</param>
/// <param name="IsReady">New enough for the guard.</param>
public sealed record AgentRunner(string? Path, string? Version, bool IsReady, string Needed);

/// <summary>
/// How Claude Code is started for a run: which program, with which rules. The rules are given for
/// this run only (--settings, --mcp-config); the person's own settings stay as they are and count too.
/// </summary>
public sealed class AgentRunProgram(IAiCliPrograms programs, IConfiguration configuration)
{
    /// <summary>The name of Toolkit's server that answers questions and permissions.</summary>
    public const string Server = "toolkit_run";
    public const string AskTool = "ask";
    public const string TokenHeader = "X-Toolkit-Run";
    public const string GuardPath = "/api/agent-run/guard";
    public const string SignalPath = "/api/agent-run/signal";
    public const string AskPath = "/api/agent-run/ask";

    /// <summary>
    /// From here on a hook that cannot be reached stops the tool call ("onFailure": "block"). An
    /// older version would let everything through when Toolkit is closed during a run.
    /// </summary>
    public static readonly Version Needed = new(2, 1, 295);

    /// <summary>How long the person may take to answer.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromHours(12);

    // Tools that would work on after the run, somewhere else or in another session.
    private const string Unwanted = "CronCreate,CronDelete,CronList,RemoteTrigger,ScheduleWakeup,EnterWorktree,ExitWorktree,SendMessage,ListAgents,PushNotification,SavePlugin,ExitPlanMode,EnterPlanMode";

    /// <summary>Desktop:ClaudeProgram names another program than the installed one.</summary>
    public async Task<AgentRunner> FindAsync(CancellationToken cancellationToken)
    {
        var finder = configuration["Desktop:ClaudeProgram"] is { Length: > 0 } own ? new AiCliPrograms(_ => [own]) : programs;
        var found = await finder.FindAsync(AiConnectionKinds.ClaudeCli, cancellationToken);
        return new AgentRunner(found?.Path, found?.Version.ToString(), found is not null && found.Version >= Needed, Needed.ToString());
    }

    /// <summary>Desktop:ClaudeModel; without it the person's own choice in Claude Code counts.</summary>
    public string? Model => configuration["Desktop:ClaudeModel"] is { Length: > 0 } model ? model : null;

    /// <summary>The command goes over standard input, so that no other program can read it.</summary>
    internal static IReadOnlyList<string> Arguments(AgentRunOrder order, string settingsFile, string serverFile, string? model = null) =>
    [
        .. model is null ? Array.Empty<string>() : ["--model", model],
        "-p", "--session-id", order.SessionId, "--name", $"Toolkit: {order.Key} Bước {order.Steps}",
        "--permission-mode", "auto", "--permission-prompt-tool", $"mcp__{Server}__{AskTool}",
        "--settings", settingsFile, "--mcp-config", serverFile, "--disallowedTools", Unwanted,
        "--output-format", "stream-json", "--verbose"
    ];

    /// <summary>The guard sees every tool call and must answer; the other events are only told.</summary>
    internal static string Settings(string address, string token)
    {
        JsonArray Hook(string path, bool blocks)
        {
            var handler = new JsonObject { ["type"] = "http", ["url"] = address + path, ["timeout"] = blocks ? 30 : 5, ["headers"] = new JsonObject { [TokenHeader] = token } };
            if (blocks)
            {
                handler["onFailure"] = "block";
            }

            return new JsonArray(new JsonObject { ["hooks"] = new JsonArray(handler) });
        }

        var hooks = new JsonObject { ["PreToolUse"] = Hook(GuardPath, blocks: true) };
        foreach (var name in new[] { "UserPromptSubmit", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "Stop", "StopFailure" })
        {
            hooks[name] = Hook(SignalPath, blocks: false);
        }

        return new JsonObject { ["hooks"] = hooks, ["disableAllHooks"] = false }.ToJsonString();
    }

    /// <summary>Without the time limit Claude Code gives up on an answer after a minute.</summary>
    internal static string ServerSettings(string address, string token) => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            [Server] = new JsonObject
            {
                ["type"] = "http", ["url"] = address + AskPath, ["timeout"] = (long)Patience.TotalMilliseconds, ["headers"] = new JsonObject { [TokenHeader] = token }
            }
        }
    }.ToJsonString();

    /// <summary>What is typed for the person: the workflow's own short command, and nothing else.</summary>
    internal static string Command(IReadOnlyList<string> sources, string key, string steps) =>
        string.Create(CultureInfo.InvariantCulture, $"{(sources.Count == 0 ? string.Empty : string.Join(',', sources) + " ")}{key} Bước {steps}");
}
