using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// Where a run that Toolkit started asks before every tool call, tells what it did, and passes its
/// questions to the person (<see cref="AgentRunProgram"/>). The token belongs to one run and ends
/// with it. Whatever goes wrong here must not look like a "yes": Claude Code stops the call on any
/// answer that is not 200.
/// </summary>
public sealed class AgentRunGateMiddleware(RequestDelegate next, ILogger<AgentRunGateMiddleware> logger)
{
    private const long MaxBody = 32_000_000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task InvokeAsync(HttpContext context, AgentRunWorker worker, IAgentSessionService sessions, IDeviceOwnerService owners)
    {
        var request = context.Request;
        var path = request.Path.Value ?? string.Empty;
        if (path is not (AgentRunProgram.GuardPath or AgentRunProgram.SignalPath or AgentRunProgram.AskPath))
        {
            await next(context);
            return;
        }

        if (request.Headers.ContainsKey("Origin") || !AgentHookGateMiddleware.IsThisComputer(request.Host.Host) || request.ContentLength is > MaxBody)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (worker.Find(request.Headers[AgentRunProgram.TokenHeader]) is not { } run || owners.OwnerId is not { } owner || owner != run.Order.UserId)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!HttpMethods.IsPost(request.Method))
        {
            // This server starts no messages of its own and keeps no session.
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner)], "agent-run"));
        try
        {
            if (path == AgentRunProgram.AskPath)
            {
                var message = await JsonNode.ParseAsync(request.Body, cancellationToken: context.RequestAborted) as JsonObject ?? [];
                var answer = await AnswerAsync(message, worker, run, context.RequestAborted);
                if (answer is null)
                {
                    context.Response.StatusCode = StatusCodes.Status202Accepted;
                    return;
                }

                await WriteAsync(context, answer);
                return;
            }

            using var body = await JsonDocument.ParseAsync(request.Body, cancellationToken: context.RequestAborted);
            var verdict = path == AgentRunProgram.GuardPath ? worker.Judge(run, body.RootElement) : AgentVerdict.None;
            if (verdict.Decision != "deny")
            {
                await TellAsync(sessions, body.RootElement);
            }

            if (verdict.Decision.Length > 0)
            {
                await WriteAsync(context, new JsonObject
                {
                    ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PreToolUse", ["permissionDecision"] = verdict.Decision, ["permissionDecisionReason"] = verdict.Reason }
                });
            }
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
        catch (OperationCanceledException)
        {
            // The run was stopped while it waited.
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            }
        }
    }

    // The guard's answer does not depend on whether the timeline could be written.
    private async Task TellAsync(IAgentSessionService sessions, JsonElement body)
    {
        try
        {
            await sessions.ReceiveAsync(body, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A report of a run could not be kept.");
        }
    }

    /// <summary>The little of the Model Context Protocol that one tool needs. Null for a notification.</summary>
    internal static async Task<JsonObject?> AnswerAsync(JsonObject message, AgentRunWorker worker, AgentRunWorker.Active run, CancellationToken cancellationToken)
    {
        if (message["id"] is not { } id)
        {
            return null;
        }

        JsonObject Result(JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };
        var parameters = message["params"] as JsonObject ?? [];
        switch (message["method"]?.ToString())
        {
            case "initialize":
                return Result(new JsonObject
                {
                    ["protocolVersion"] = parameters["protocolVersion"]?.ToString() ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = AgentRunProgram.Server, ["version"] = "1" }
                });
            case "ping":
                return Result([]);
            case "tools/list":
                return Result(new JsonObject
                {
                    ["tools"] = new JsonArray(new JsonObject
                    {
                        ["name"] = AgentRunProgram.AskTool,
                        ["description"] = "Claude Code itself asks the person here before a tool runs. Never call it.",
                        ["inputSchema"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject { ["tool_name"] = new JsonObject { ["type"] = "string" }, ["input"] = new JsonObject { ["type"] = "object" }, ["tool_use_id"] = new JsonObject { ["type"] = "string" } },
                            ["required"] = new JsonArray("tool_name", "input")
                        }
                    })
                });
            case "tools/call" when parameters["name"]?.ToString() == AgentRunProgram.AskTool && parameters["arguments"] is JsonObject asked && asked["input"] is JsonObject input:
                var decision = await worker.AskAsync(run, asked["tool_name"]?.ToString() ?? string.Empty, input, cancellationToken);
                return Result(new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = decision.ToJsonString(Json) }) });
            default:
                return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found." } };
        }
    }

    private static Task WriteAsync(HttpContext context, JsonObject answer)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(answer.ToJsonString(Json), context.RequestAborted);
    }
}
