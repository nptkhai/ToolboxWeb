using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Ai.Mcp;

namespace ToolboxWeb.Web.Controllers;

/// <summary>
/// Toolkit's MCP server (docs/AI_PLAN.md, stage 4): AI apps on this computer ask Jira here, read
/// only. Desktop only, and only behind <see cref="McpGateMiddleware"/>, which checks the token.
/// Not marked [AllowWhenUnlicensed]: an ended desktop license stops it, as it stops the rest of AI.
/// </summary>
[NotInWebMode]
[Authorize]
[AiAccessRequired]
[AiLocalOnly]
[McpEndpoint]
[IgnoreAntiforgeryToken]
public sealed class McpController(IMcpToolHost host, IMcpAccessService access, McpCaller caller) : Controller
{
    private const int MaxMessage = 256 * 1024;

    [HttpPost(McpEndpoint.Path)]
    [RequestSizeLimit(MaxMessage)]
    public async Task<IActionResult> Message()
    {
        if (caller.ClientId == 0)
        {
            return NotFound();
        }

        if (!Request.HasJsonContentType())
        {
            return StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var version = Request.Headers["MCP-Protocol-Version"].ToString();
        if (version.Length > 0 && !McpProtocol.Versions.Contains(version))
        {
            return Answer(McpProtocol.Error(null, McpProtocol.InvalidRequest, "Unsupported protocol version."), StatusCodes.Status400BadRequest);
        }

        JsonNode? message;
        try
        {
            message = await JsonNode.ParseAsync(Request.Body, cancellationToken: HttpContext.RequestAborted);
        }
        catch (JsonException)
        {
            return Answer(McpProtocol.Error(null, McpProtocol.ParseError, "Not JSON."), StatusCodes.Status400BadRequest);
        }

        try
        {
            if (message is JsonObject { } request && request["method"] is JsonValue method && method.TryGetValue<string>(out var name) && name == "initialize")
            {
                await access.TouchAsync(caller.ClientId, null, HttpContext.RequestAborted);
            }

            var answer = await McpProtocol.HandleAsync(message, host, HttpContext.RequestAborted);
            return answer is null ? Accepted() : Answer(answer, StatusCodes.Status200OK);
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The app cancelled: nobody reads this answer.
            return new EmptyResult();
        }
    }

    /// <summary>This server starts no messages of its own and keeps no session to end.</summary>
    [HttpGet(McpEndpoint.Path)]
    [HttpDelete(McpEndpoint.Path)]
    public IActionResult NoStream()
    {
        Response.Headers.Allow = "POST";
        return caller.ClientId == 0 ? NotFound() : StatusCode(StatusCodes.Status405MethodNotAllowed);
    }

    private ContentResult Answer(JsonNode message, int status) => new() { Content = McpProtocol.Write(message), ContentType = "application/json", StatusCode = status };
}
