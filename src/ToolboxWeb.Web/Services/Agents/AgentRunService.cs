using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Files;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>What the person does with runs of the AI: start, answer, stop, and see what came of them.</summary>
public interface IAgentRunService
{
    /// <summary>Whether Claude Code can be started, the repositories to pick from, and why the queue stands still.</summary>
    Task<AgentWorkRunner> GetRunnerAsync(CancellationToken cancellationToken = default);

    /// <summary>The runs of the last day and those that are not over.</summary>
    Task<IReadOnlyList<AgentWorkRun>> GetRunsAsync(CancellationToken cancellationToken = default);

    Task<int> StartAsync(AgentWorkRunRequest? request, CancellationToken cancellationToken = default);

    void Reply(AgentWorkReplyRequest? request);

    Task StopAsync(int? id);

    void Resume();

    Task<AgentWorkRunner> SaveSettingsAsync(AgentWorkSettingsRequest? request, CancellationToken cancellationToken = default);

    /// <summary>Shows the folder with the files as they were before the run.</summary>
    Task ShowBackupAsync(int id, CancellationToken cancellationToken = default);
}

public sealed class AgentRunService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAgentWorkService work,
    AgentWorkspace workspace,
    AgentRunWorker worker,
    AgentRunProgram program,
    IAiConnectionService rules,
    IAgentBranchService branches,
    IGitReader git,
    IStringLocalizer<SharedResource> localizer) : IAgentRunService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Shown = TimeSpan.FromHours(24);
    private const int MaxRuns = 40;
    private const int MaxWaiting = 20;
    private const int MaxQuestion = 4000;

    public async Task<AgentWorkRunner> GetRunnerAsync(CancellationToken cancellationToken = default)
    {
        var root = await RootAsync(cancellationToken);
        var chosen = await rules.GetRulesAsync(cancellationToken);
        var repos = AgentWorkspace.PlacesOf(root).Repos.ToList();
        return new AgentWorkRunner(await program.FindAsync(cancellationToken), repos, worker.Paused, AgentWorkspace.WorkflowsOf(root), chosen.AgentParallel,
            repos.Select(x => new AgentWorkSplit(x, IsSplit(chosen, root, x), GitWorktrees.IsHuge(Path.Combine(root, x)))).ToList());
    }

    public async Task<AgentWorkRunner> SaveSettingsAsync(AgentWorkSettingsRequest? request, CancellationToken cancellationToken = default)
    {
        var root = await RootAsync(cancellationToken);
        var saved = await rules.GetRulesAsync(cancellationToken);
        saved.AgentParallel = Math.Clamp(request?.Parallel ?? 0, 1, AiRules.MaxAgentParallel);
        saved.AgentSplit = AgentWorkspace.PlacesOf(root).Repos.ToDictionary(x => x, x => request?.Split?.Contains(x, StringComparer.OrdinalIgnoreCase) == true);
        await rules.SaveRulesAsync(saved, cancellationToken);
        worker.SetParallel(saved.AgentParallel);
        return await GetRunnerAsync(cancellationToken);
    }

    private static bool IsSplit(AiRules rules, string root, string repo) => rules.AgentSplit.TryGetValue(repo, out var split) ? split : !GitWorktrees.IsHuge(Path.Combine(root, repo));

    /// <summary>
    /// Where a run works on source: the repositories it needs a copy of first, and those it uses as
    /// they are. Code that was begun in the person's own copy is finished there.
    /// </summary>
    private async Task<(List<string> Split, List<string> Whole)> PlacesAsync(string root, Dossier? dossier, AgentWorkflow flow, string steps, IReadOnlyList<DossierPath> scope, IReadOnlyList<string> sources, CancellationToken cancellationToken)
    {
        if (dossier is null || flow.StepOf(steps) < flow.Code)
        {
            return ([], []);
        }

        var isCode = steps == flow.Approve;
        var copies = await branches.CopiesAsync(currentUser.UserId, root, dossier.Key, cancellationToken);
        var repos = (isCode ? scope.Select(x => x.Repo) : sources).Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !copies.ContainsKey(x)).ToList();
        var chosen = await rules.GetRulesAsync(cancellationToken);
        var split = new List<string>();
        foreach (var repo in isCode ? repos.Where(x => IsSplit(chosen, root, x)) : [])
        {
            var open = (await git.StatusAsync(Path.Combine(root, repo), cancellationToken))?.Files.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var files = scope.Where(x => x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase) && open.Contains(x.Path.Replace('\\', '/'))).Select(x => $@"{repo}\{x.Path}").ToList();
            if (files.Count == 0)
            {
                split.Add(repo);
            }
            else if (dossier.StateOf(flow.Code) != DossierStates.Done)
            {
                // The copy would begin without them, and they would be in the way of its changes later.
                throw Fail("AgentWork.Error.Run.Dirty", string.Join(", ", files.Take(5)) + (files.Count > 5 ? "…" : string.Empty));
            }
        }

        return (split, repos.Except(split).ToList());
    }

    public async Task<IReadOnlyList<AgentWorkRun>> GetRunsAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var since = DateTime.UtcNow - Shown;
        var rows = await db.AgentRuns.AsNoTracking()
            .Where(x => x.UserId == userId && (x.QueuedAt >= since || (x.State != AgentRunStates.Done && x.State != AgentRunStates.Failed && x.State != AgentRunStates.Stopped)))
            .OrderByDescending(x => x.Id).Take(MaxRuns).ToListAsync(cancellationToken);
        // After the rows: the worker remembers the answer before it writes that a run is over.
        var now = worker.Snapshot().GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
        return rows.Select(x =>
        {
            var seen = now.GetValueOrDefault(x.Id);
            var state = seen is not null && !AgentRunStates.IsOver(x.State) && !AgentRunStates.IsOver(seen.State) ? seen.State : x.State;
            return new AgentWorkRun(x.Id, x.IssueKey, x.Workflow, x.Steps, x.Command, state, x.Reason, x.SessionId, Utc(x.QueuedAt), x.StartedAt is { } from ? Utc(from) : null, x.EndedAt is { } to ? Utc(to) : null,
                seen?.Request, seen?.Answer ?? string.Empty, x.Report is null ? null : JsonSerializer.Deserialize<AgentRunReport>(x.Report, Json), x.Follow, x.ByItself);
        }).ToList();
    }

    public async Task<int> StartAsync(AgentWorkRunRequest? request, CancellationToken cancellationToken = default)
    {
        var root = await RootAsync(cancellationToken);
        var key = (request?.Key ?? string.Empty).Trim().ToUpperInvariant();
        var steps = request?.Steps ?? string.Empty;
        var question = (request?.Question ?? string.Empty).Trim();
        var entry = DossierReader.IsKey(key) ? workspace.Read(root).Entries.FirstOrDefault(x => x.Dossier.Key == key) : null;
        // An issue keeps the workflow it began with: two of them would leave two plans in one folder.
        var flow = entry?.Dossier.Flow ?? AgentWorkflow.Of(request?.Workflow);
        if (AgentWorkflow.Find(request?.Workflow) is { } wanted && wanted != flow)
        {
            throw Fail("AgentWork.Error.Run.Workflow", key);
        }

        if (!DossierReader.IsKey(key) || !flow.Allows(steps) || question.Length > MaxQuestion)
        {
            throw Fail("AgentWork.Error.Run.Input");
        }

        if (flow != AgentWorkflow.Docs && !AgentWorkspace.WorkflowsOf(root).Contains(flow.Id))
        {
            throw Fail("AgentWork.Error.Run.NoPrompts", localizer["AgentWork.Flow." + flow.Id].Value);
        }

        if (!(await program.FindAsync(cancellationToken)).IsReady)
        {
            throw Fail("AgentWork.Error.Run.Program", AgentRunProgram.Needed);
        }

        if (worker.IsBusy(key) || worker.Snapshot().Count(x => x.State == AgentRunStates.Queued) >= MaxWaiting)
        {
            throw Fail("AgentWork.Error.Run.Busy", key);
        }

        var repos = AgentWorkspace.PlacesOf(root).Repos;
        var picked = (request?.Sources ?? []).Select(x => repos.FirstOrDefault(y => y.Equals(x, StringComparison.OrdinalIgnoreCase)) ?? throw Fail("AgentWork.Error.Run.Repo", x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (entry is null && !steps.StartsWith('1'))
        {
            throw Fail("AgentWork.Error.NotFound");
        }

        if (entry?.Dossier.Problems.Contains("twoFolders") == true)
        {
            throw Fail("AgentWork.Error.Write.TwoFolders");
        }

        if (request?.PromptId is { } promptId)
        {
            var userId = currentUser.UserId;
            var prompt = await db.PromptTemplates.AsNoTracking().Where(x => x.Id == promptId && x.UserId == userId).Select(x => x.Content).FirstOrDefaultAsync(cancellationToken) ?? throw Fail("AgentWork.Error.Run.Prompt");
            question = string.Join("\n\n", new[] { question, prompt.Trim() }.Where(x => x.Length > 0));
        }

        var scope = steps == flow.Approve ? ScopeOf(entry!.Dossier) : [];
        var sources = picked.Count > 0 ? picked : entry?.Dossier.Sources ?? [];
        var (split, whole) = await PlacesAsync(root, entry?.Dossier, flow, steps, scope, sources, cancellationToken);
        worker.SetParallel((await rules.GetRulesAsync(cancellationToken)).AgentParallel);
        var command = flow.Command(sources, key, steps);
        var target = await TargetAsync(key, flow, steps, request?.Count ?? 0, cancellationToken);
        var run = new AgentRun { UserId = currentUser.UserId, IssueKey = key, Workflow = flow.Id, Steps = steps, Command = command, State = AgentRunStates.Queued, SessionId = Guid.NewGuid().ToString(), QueuedAt = DateTime.UtcNow, Follow = target is not null };
        db.AgentRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        var folder = entry?.Folder ?? Path.Combine(root, AgentWorkspace.TaskFolder, AgentWorkspace.IssuesFolder, key[..key.LastIndexOf('-')], key);
        worker.Enqueue(new AgentRunOrder(run.Id, run.UserId, key, steps, command, question, run.SessionId, root, folder, scope, flow.Id, sources, whole) { Split = split });
        return run.Id;
    }

    /// <summary>Where the batch goes from this step on. The choice row keeps it, so that it can go on after an answer, an error or a restart.</summary>
    private async Task<int?> TargetAsync(string key, AgentWorkflow flow, string order, int count, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var row = await db.AgentIssues.FirstOrDefaultAsync(x => x.UserId == userId && x.IssueKey == key, cancellationToken);
        if (AgentWorkflow.IsAsk(order))
        {
            // A question in between: the batch waits where it is.
            return row?.TargetStep;
        }

        var step = flow.StepOf(order);
        var target = count > 0 ? Math.Min(flow.Last, step + count - 1) : row?.TargetStep;
        // One step is no batch, and an old goal that is behind is none any more.
        target = target > step ? target : null;
        if (row is null && target is not null)
        {
            db.AgentIssues.Add(row = new AgentIssue { UserId = userId, IssueKey = key });
        }

        if (row is not null)
        {
            row.TargetStep = target;
        }

        return target;
    }

    /// <summary>The approval of code: what the workflow asks for must stand in the files, not only on the screen.</summary>
    private List<DossierPath> ScopeOf(Dossier dossier)
    {
        var files = dossier.Scope.Where(x => x is { Kind: DossierPath.File, Repo.Length: > 0 }).ToList();
        return !dossier.IsLocked || dossier.Decisions.Any(x => !x.IsSettled) || files.Count == 0 ? throw Fail("AgentWork.Error.Run.NotLocked", dossier.Key) : files;
    }

    public void Reply(AgentWorkReplyRequest? request)
    {
        var answers = (request?.Answers ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x => x.Key, x => x.Value.Trim(), StringComparer.Ordinal);
        if (request?.Id is null || !worker.Reply(request.Run, request.Id, new AgentRunReply(request.Allow, answers, (request.Note ?? string.Empty).Trim())))
        {
            throw Fail("AgentWork.Error.Run.Gone");
        }
    }

    public Task StopAsync(int? id) => worker.StopRunAsync(id);

    public void Resume() => worker.Resume();

    public async Task ShowBackupAsync(int id, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var text = await db.AgentRuns.AsNoTracking().Where(x => x.Id == id && x.UserId == userId).Select(x => x.Report).FirstOrDefaultAsync(cancellationToken);
        var folder = text is null ? null : JsonSerializer.Deserialize<AgentRunReport>(text, Json)?.Backup;
        if (folder is null || !Directory.Exists(folder) || !OperatingSystem.IsWindows())
        {
            throw Fail("AgentWork.Error.Run.NoBackup");
        }

        Infrastructure.Files.WindowsShell.RevealInExplorer(folder);
    }

    private async Task<string> RootAsync(CancellationToken cancellationToken) => await work.GetWorkspaceAsync(cancellationToken) ?? throw Fail("AgentWork.Error.NoFolder");

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private AiUserException Fail(string key, params object[] values) => new(values.Length == 0 ? localizer[key].Value : localizer[key, values].Value);
}
