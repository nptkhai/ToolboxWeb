using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Web.Services.Ai.Mcp;

/// <summary>Who may ask Jira through Toolkit's MCP server, and with which tools (the tab "AI connections").</summary>
public interface IMcpAccessService
{
    Task<McpState> GetStateAsync(CancellationToken cancellationToken = default);

    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    Task SetToolAsync(string? tool, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Adds an AI app and answers with its configuration, the only time its token is told.</summary>
    /// <param name="address">Where this Toolkit answers MCP.</param>
    Task<McpSetupView> AddClientAsync(McpClientInput input, string address, CancellationToken cancellationToken = default);

    /// <summary>The app's token stops working at once.</summary>
    Task DeleteClientAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>The app a token belongs to, anyone's; null when none.</summary>
    Task<AiMcpClient?> FindByTokenAsync(string? token, CancellationToken cancellationToken = default);

    /// <summary>Remembers that an app connected (no tool) or used a tool. Never what it asked.</summary>
    Task TouchAsync(int clientId, string? tool, CancellationToken cancellationToken = default);
}

public sealed class McpAccessService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAiConnectionService connections,
    IAiCliPrograms programs,
    AppModeInfo mode,
    IActivityLogService activityLog,
    IStringLocalizer<SharedResource> localizer) : IMcpAccessService
{
    public const int MaxClients = 20;
    public const int MaxNameLength = 120;
    private const string TokenStart = "tkm_";

    private static readonly TimeSpan LookLimit = TimeSpan.FromSeconds(10);

    public async Task<McpState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var rules = await connections.GetRulesAsync(cancellationToken);
        var clients = await Mine().AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);
        return new McpState(
            rules.Enabled,
            rules.Mcp.Enabled,
            McpTools.All.Select(x => new McpToolView(x.Name, !rules.Mcp.ToolsOff.Contains(x.Name))).ToList(),
            clients.Select(x => new McpClientView(x.Id, x.Name, x.App, Utc(x.CreatedAt), x.LastUsedAt is { } at ? Utc(at) : null, x.LastTool, x.Calls)).ToList());
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var rules = await connections.GetRulesAsync(cancellationToken);
        if (rules.Mcp.Enabled == enabled)
        {
            return;
        }

        rules.Mcp.Enabled = enabled;
        await connections.SaveRulesAsync(rules, cancellationToken);
        await LogAsync(ActivityActionType.Update, null, localizer[enabled ? "ActivityLog.McpEnabled" : "ActivityLog.McpDisabled"].Value);
    }

    public async Task SetToolAsync(string? tool, bool enabled, CancellationToken cancellationToken = default)
    {
        if (!McpTools.IsKnown(tool))
        {
            throw Fail("Ai.InvalidRequest");
        }

        var rules = await connections.GetRulesAsync(cancellationToken);
        rules.Mcp.ToolsOff.RemoveAll(x => x == tool);
        if (!enabled)
        {
            rules.Mcp.ToolsOff.Add(tool!);
        }

        await connections.SaveRulesAsync(rules, cancellationToken);
    }

    public async Task<McpSetupView> AddClientAsync(McpClientInput input, string address, CancellationToken cancellationToken = default)
    {
        var name = (input.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            throw Fail("Ai.Mcp.NameNeeded", MaxNameLength);
        }

        if (!McpApps.IsKnown(input.App))
        {
            throw Fail("Ai.InvalidRequest");
        }

        if (await Mine().CountAsync(cancellationToken) >= MaxClients)
        {
            throw Fail("Ai.Mcp.TooMany", MaxClients);
        }

        var claude = input.App == McpApps.ClaudeCode ? await FindClaudeAsync(cancellationToken) : null;
        var token = TokenStart + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var client = new AiMcpClient { UserId = currentUser.UserId, Name = name, App = input.App!, TokenHash = HashOf(token), CreatedAt = DateTime.UtcNow };
        db.AiMcpClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        await LogAsync(ActivityActionType.Create, client.Id, localizer["ActivityLog.McpClientAdded", name].Value);
        return new McpSetupView(client.Id, client.App, McpSetup.Write(client.App, McpCommand.Of(mode.DataRoot), token, address, claude));
    }

    public async Task DeleteClientAsync(int id, CancellationToken cancellationToken = default)
    {
        var client = await Mine().FirstOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw Fail("Ai.Mcp.NotFound");
        db.AiMcpClients.Remove(client);
        await db.SaveChangesAsync(cancellationToken);
        await LogAsync(ActivityActionType.Delete, id, localizer["ActivityLog.McpClientDeleted", client.Name].Value);
    }

    public async Task<AiMcpClient?> FindByTokenAsync(string? token, CancellationToken cancellationToken = default)
    {
        // Looked up by its hash: how long that takes says nothing about the token.
        if (token is null || token.Length > 200 || !token.StartsWith(TokenStart, StringComparison.Ordinal))
        {
            return null;
        }

        var hash = HashOf(token);
        return await db.AiMcpClients.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);
    }

    public Task TouchAsync(int clientId, string? tool, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var row = db.AiMcpClients.Where(x => x.Id == clientId);
        return tool is null
            ? row.ExecuteUpdateAsync(x => x.SetProperty(c => c.LastUsedAt, now), cancellationToken)
            : row.ExecuteUpdateAsync(x => x.SetProperty(c => c.LastUsedAt, now).SetProperty(c => c.LastTool, tool).SetProperty(c => c.Calls, c => c.Calls + 1), cancellationToken);
    }

    // 32 random bytes need no slow hash.
    internal static string HashOf(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private async Task<string?> FindClaudeAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LookLimit);
        try
        {
            return (await programs.FindAsync(AiConnectionKinds.ClaudeCli, limit.Token))?.Path;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private Task LogAsync(ActivityActionType action, int? id, string text) =>
        activityLog.LogAsync(currentUser.UserId, action, ActivityEntityType.AiConnection, id?.ToString(), text);

    private IQueryable<AiMcpClient> Mine()
    {
        var userId = currentUser.UserId;
        return db.AiMcpClients.Where(x => x.UserId == userId);
    }

    private static DateTime Utc(DateTime at) => DateTime.SpecifyKind(at, DateTimeKind.Utc);

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}
