using System.Text.Json.Nodes;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;

namespace ToolboxWeb.Web.Services.Ai.Mcp;

/// <summary>
/// What the MCP server answers: the tools the person left on, over the owner's Jira connection
/// (<see cref="JiraReadTools"/> reads). Remembers which app used which tool, never what it asked.
/// </summary>
public sealed class McpJiraTools(
    IDesktopJiraService jira,
    IJiraReadTools reader,
    IAiConnectionService connections,
    IMcpAccessService access,
    McpCaller caller,
    IStringLocalizer<SharedResource> localizer) : IMcpToolHost
{
    public async Task<IReadOnlyList<McpTool>> ListAsync(CancellationToken cancellationToken)
    {
        var off = (await connections.GetRulesAsync(cancellationToken)).Mcp.ToolsOff;
        return McpTools.All.Where(x => !off.Contains(x.Name)).ToList();
    }

    public async Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken)
    {
        if ((await connections.GetRulesAsync(cancellationToken)).Mcp.ToolsOff.Contains(name))
        {
            return Refused("Ai.Mcp.ToolOff");
        }

        await access.TouchAsync(caller.ClientId, name, cancellationToken);
        return await jira.GetSessionAsync(cancellationToken) is { } session
            ? await reader.RunAsync(session, name, arguments, cancellationToken)
            : Refused("Ai.Mcp.NoJira");
    }

    private McpToolResult Refused(string key) => new(localizer[key].Value, IsError: true);
}
