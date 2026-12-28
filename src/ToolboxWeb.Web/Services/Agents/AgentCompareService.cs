using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>The two workflows side by side, from the issues' files, the runs of Toolkit and the sessions of Claude Code.</summary>
public interface IAgentCompareService
{
    /// <param name="period">"same": since the first issue of the eight steps, "90": the last 90 days, "all".</param>
    Task<AgentWorkCompare> GetAsync(string? period, CancellationToken cancellationToken = default);
}

public sealed class AgentCompareService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAgentWorkService work,
    AgentWorkspace workspace,
    IStringLocalizer<SharedResource> localizer) : IAgentCompareService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AgentWorkCompare> GetAsync(string? period, CancellationToken cancellationToken = default)
    {
        var root = await work.GetWorkspaceAsync(cancellationToken) ?? throw new AiUserException(localizer["AgentWork.Error.NoFolder"].Value);
        var entries = workspace.Read(root).Entries;
        var from = period switch
        {
            "all" => (DateTime?)null,
            "90" => DateTime.UtcNow.AddDays(-90),
            // Before the trial began there is nothing to hold the old workflow against but its last month.
            _ => entries.Where(x => x.Dossier.Flow == AgentWorkflow.Eight).Select(x => (DateTime?)x.StartedAt).Min()?.Date ?? DateTime.UtcNow.AddDays(-30)
        };
        var turns = await TurnsAsync(cancellationToken);
        var issues = entries.Where(x => from is null || x.StartedAt >= from).Select(x => AgentComparison.Issue(x, turns)).OrderByDescending(x => x.StartedAt).ToList();
        return new AgentWorkCompare(from, AgentComparison.Enough, [AgentComparison.Sum(AgentWorkflow.DocsId, issues), AgentComparison.Sum(AgentWorkflow.EightId, issues)], issues);
    }

    private async Task<List<AgentTurn>> TurnsAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var runs = await db.AgentRuns.AsNoTracking().Where(x => x.UserId == userId && x.StartedAt != null).ToListAsync(cancellationToken);
        var own = runs.Select(x => x.SessionId).ToHashSet(StringComparer.Ordinal);
        // The sessions of runs report as well; they are counted once, as runs.
        var sessions = (await db.AgentSessions.AsNoTracking().Where(x => x.UserId == userId).Select(x => new { x.Id, x.SessionId }).ToListAsync(cancellationToken)).Where(x => !own.Contains(x.SessionId)).Select(x => x.Id).ToHashSet();
        string[] kinds = [AgentKinds.Prompt, AgentKinds.Ask, AgentKinds.Stop, AgentKinds.Failed, AgentKinds.Interrupt, AgentKinds.End];
        var events = await db.AgentEvents.AsNoTracking().Where(x => x.Session!.UserId == userId && kinds.Contains(x.Kind)).ToListAsync(cancellationToken);
        return runs.Select(x => new AgentTurn(
                x.IssueKey, x.Steps, x.QueuedAt, x.StartedAt!.Value, x.EndedAt, TimeSpan.FromSeconds(x.WaitedSeconds), x.ByItself, x.State == AgentRunStates.Done,
                x.Report is null ? 0 : JsonSerializer.Deserialize<AgentRunReport>(x.Report, Json)!.Changes.Count(y => y.Place is "outside" or "rules"), x.Cost))
            .Concat(AgentComparison.TurnsOf(events.Where(x => sessions.Contains(x.AgentSessionId)))).ToList();
    }
}
