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
    internal static IReadOnlyList<string> Arguments(AgentRunOrder order, string settingsFile, string serverFile, string? model = null, string? agentsFile = null) =>
    [
        .. model is null ? Array.Empty<string>() : ["--model", model],
        .. order.Copies.Values.SelectMany(x => new[] { "--add-dir", x }), .. CopiesText(order) is { } words ? ["--append-system-prompt", words] : Array.Empty<string>(),
        "-p", "--session-id", order.SessionId, "--name", $"Toolkit: {order.Key} Bước {order.Steps}",
        "--permission-mode", "auto", "--permission-prompt-tool", $"mcp__{Server}__{AskTool}",
        "--settings", settingsFile, "--mcp-config", serverFile, .. agentsFile is null ? Array.Empty<string>() : ["--agents", agentsFile], "--disallowedTools", Unwanted,
        "--output-format", "stream-json", "--verbose"
    ];

    /// <summary>Tells the AI where the source of this issue is; null when it is where it always was.</summary>
    internal static string? CopiesText(AgentRunOrder order) => order.Copies.Count == 0 ? null : $"""
        Issue {order.Key} có bản làm việc riêng cho mã nguồn, trên nhánh {GitWorktrees.BranchOf(order.Key)}:
        {string.Join('\n', order.Copies.Select(x => $"- repo `{x.Key}` → `{x.Value}`"))}
        - Đường dẫn `repo\...` trong hồ sơ, Scope Lock và prompt chỉ tệp tương ứng trong bản riêng. Đọc, sửa, build, chạy test và chạy `git status`, `git diff` ở bản riêng. Không sửa repo chính.
        - Trong hồ sơ vẫn ghi đường dẫn theo repo như cũ, không ghi đường dẫn bản riêng.
        - Bản riêng chưa có kết quả build cũ. Thiếu DLL trong thư mục bin của project khác thì build project đó trước, theo tham chiếu trong tệp project; đó không phải lỗi của code.
        - `packages` và `node_modules` dùng chung với repo chính: không cài, không xóa gì trong đó.
        - CodeGraph và công cụ tìm kiếm theo chỉ mục chỉ biết repo chính; đọc lại tệp trong bản riêng trước khi sửa.
        - Khi giao việc cho sub-agent, ghi rõ đường dẫn bản riêng. Người dùng tự đưa code về nhánh đang làm bằng Toolkit.
        """;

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
}
