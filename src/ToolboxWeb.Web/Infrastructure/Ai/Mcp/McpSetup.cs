using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Infrastructure.Ai.Mcp;

/// <summary>How the AI app starts the bridge (<see cref="McpBridge"/>).</summary>
public sealed record McpCommand(string Program, IReadOnlyList<string> Arguments)
{
    /// <summary>This very program. Run through dotnet.exe, the app's own file comes first.</summary>
    public static McpCommand Of(string dataRoot)
    {
        var program = Environment.ProcessPath ?? "ToolboxWeb.Web.exe";
        string[] own = Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? [typeof(McpCommand).Assembly.Location] : [];
        return new McpCommand(program, [.. own, McpBridge.Switch, dataRoot]);
    }
}

/// <summary>The text the person copies into an AI app. It holds the token, so it is made once and never kept.</summary>
public static class McpSetup
{
    public const string ServerName = "toolkit";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="address">The MCP address of the running Toolkit, for apps that connect over HTTP.</param>
    /// <param name="claude">Claude Code's own path: its installer does not always put it on PATH.</param>
    public static string Write(string app, McpCommand command, string token, string address, string? claude) => app switch
    {
        McpApps.ClaudeDesktop => new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [ServerName] = new JsonObject
                {
                    ["command"] = command.Program,
                    ["args"] = new JsonArray([.. command.Arguments.Select(x => JsonValue.Create(x))]),
                    ["env"] = new JsonObject { [McpBridge.TokenVariable] = token }
                }
            }
        }.ToJsonString(Json),

        // A TOML basic string takes the same escapes as a JSON one.
        McpApps.Codex => $"""
            [mcp_servers.{ServerName}]
            command = {Quote(command.Program)}
            args = [{string.Join(", ", command.Arguments.Select(Quote))}]
            env = {Braces($"{McpBridge.TokenVariable} = {Quote(token)}")}
            """,

        McpApps.ClaudeCode => string.Join(' ',
            [$"& {Shell(claude ?? "claude")} mcp add {ServerName} --scope user --env {McpBridge.TokenVariable}={token} --", Shell(command.Program), .. command.Arguments.Select(Shell)]),

        _ => $"""
            URL: {address}
            Authorization: Bearer {token}
            """
    };

    private static string Braces(string inside) => "{ " + inside + " }";

    private static string Quote(string value) => JsonSerializer.Serialize(value, Json);

    // PowerShell: nothing is replaced inside single quotes.
    private static string Shell(string value) => value.StartsWith("--", StringComparison.Ordinal) ? value : "'" + value.Replace("'", "''") + "'";
}
