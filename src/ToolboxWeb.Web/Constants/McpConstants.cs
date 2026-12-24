namespace ToolboxWeb.Web.Constants;

/// <summary>The AI apps Toolkit writes an MCP configuration for (Infrastructure/Ai/Mcp/McpSetup.cs).</summary>
public static class McpApps
{
    public const string ClaudeDesktop = "claude-desktop";
    public const string Codex = "codex";
    public const string ClaudeCode = "claude-code";

    /// <summary>Any other app that speaks MCP over HTTP.</summary>
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [ClaudeDesktop, Codex, ClaudeCode, Other];

    public static bool IsKnown(string? app) => app is not null && All.Contains(app);
}
