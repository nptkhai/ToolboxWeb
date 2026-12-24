namespace ToolboxWeb.Web.Domain;

/// <summary>
/// An AI app on this computer (Claude Desktop, Codex…) that may ask Jira through Toolkit's MCP
/// server (Services/Ai/Mcp). Its token is shown once and kept only as a hash. What it asks and
/// gets is never stored: only when it last asked, with which tool, and how often.
/// </summary>
public class AiMcpClient
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>One of <see cref="Constants.McpApps"/>.</summary>
    public string App { get; set; } = string.Empty;

    /// <summary>SHA-256 of the token, in hex.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The last time it connected or used a tool.</summary>
    public DateTime? LastUsedAt { get; set; }
    public string? LastTool { get; set; }
    public int Calls { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
