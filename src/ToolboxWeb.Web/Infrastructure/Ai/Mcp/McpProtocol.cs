using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Ai.Mcp;

/// <param name="IsError">The model reads why it did not work and can tell the person.</param>
public sealed record McpToolResult(string Text, bool IsError = false);

/// <summary>What stands behind the protocol: Jira (Services/Ai/Mcp/McpJiraTools.cs), or a reason why not (McpBridge).</summary>
public interface IMcpToolHost
{
    Task<IReadOnlyList<McpTool>> ListAsync(CancellationToken cancellationToken);

    /// <param name="name">A name of <see cref="McpTools.All"/>.</param>
    Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken);
}

/// <summary>
/// The part of the Model Context Protocol a read-only server with tools needs (specification
/// 2025-11-25): initialize, ping, tools/list and tools/call, one message at a time and without
/// sessions. Written here because the official package did not build with this app while it was on
/// .NET 9 (docs/AI_PLAN.md, stage 4). Clients of the 2026-07-28 version fall back to this one.
/// Tests: tests/ToolboxWeb.Tests/McpTests.cs.
/// </summary>
public static class McpProtocol
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;

    /// <summary>Newest first; what this server does is the same in all of them.</summary>
    public static readonly IReadOnlyList<string> Versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    // Vietnamese stays readable, and shorter for the model, than as \u escapes.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>One line, as standard input and output need it.</summary>
    public static string Write(JsonNode message) => message.ToJsonString(Json);

    /// <summary>The answer to one message, or null when it takes none (notifications).</summary>
    public static async Task<JsonObject?> HandleAsync(JsonNode? message, IMcpToolHost host, CancellationToken cancellationToken)
    {
        if (message is not JsonObject request || TextOf(request["jsonrpc"]) != "2.0")
        {
            return Error(null, InvalidRequest, "Expected one JSON-RPC 2.0 message.");
        }

        var method = TextOf(request["method"]);
        if (!request.ContainsKey("id") || method is null)
        {
            // A notification, or an answer to a question this server never asks.
            return method is null && !request.ContainsKey("result") && !request.ContainsKey("error")
                ? Error(IdOf(request), InvalidRequest, "The message has no method.")
                : null;
        }

        var id = IdOf(request);
        if (id is null)
        {
            return Error(null, InvalidRequest, "The id must be a text or a number.");
        }

        var parameters = request["params"] as JsonObject ?? [];
        switch (method)
        {
            case "initialize":
                var asked = TextOf(parameters["protocolVersion"]);
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = asked is not null && Versions.Contains(asked) ? asked : Versions[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "toolkit", ["title"] = "Toolkit", ["version"] = AppVersion.Version },
                    ["instructions"] = McpTools.Instructions
                });
            case "ping":
                return Result(id, []);
            case "tools/list":
                return Result(id, new JsonObject { ["tools"] = new JsonArray([.. (await host.ListAsync(cancellationToken)).Select(Describe)]) });
            case "tools/call":
                var name = TextOf(parameters["name"]);
                if (!McpTools.IsKnown(name))
                {
                    return Error(id, InvalidParams, "Unknown tool.");
                }

                var result = await host.CallAsync(name!, parameters["arguments"] as JsonObject ?? [], cancellationToken);
                return Result(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Text }),
                    ["isError"] = result.IsError
                });
            default:
                return Error(id, MethodNotFound, "Method not found.");
        }
    }

    public static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    /// <summary>The request's id, or null when it has none that is allowed.</summary>
    public static JsonNode? IdOf(JsonObject request) =>
        request["id"] is JsonValue id && id.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? request["id"] : null;

    private static JsonObject Result(JsonNode id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };

    private static JsonNode Describe(McpTool tool) => new JsonObject
    {
        ["name"] = tool.Name,
        ["description"] = tool.Description,
        ["inputSchema"] = tool.InputSchema.DeepClone(),
        // Apps that ask before every use may let these through.
        ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["destructiveHint"] = false, ["idempotentHint"] = true }
    };

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
