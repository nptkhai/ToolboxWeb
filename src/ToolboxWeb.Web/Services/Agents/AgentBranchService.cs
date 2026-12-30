using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Agents;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>
/// The copies of repositories an issue has of its own while the AI writes code for it: made when the
/// code is approved, brought back and taken away when the person says so (docs/knowledge/ai-work.md).
/// </summary>
public interface IAgentBranchService
{
    /// <summary>The copies there are, for a run: repository → folder.</summary>
    Task<IReadOnlyDictionary<string, string>> CopiesAsync(string userId, string root, string key, CancellationToken cancellationToken = default);

    /// <summary>Makes the copies that are missing, for a run.</summary>
    Task<IReadOnlyDictionary<string, string>> OpenAsync(string userId, string root, string key, IReadOnlyList<string> repos, CancellationToken cancellationToken = default);

    /// <summary>What the copies of an issue hold and whether it was brought back and committed.</summary>
    Task<IReadOnlyList<AgentWorkBranch>> GetAsync(string? key, CancellationToken cancellationToken = default);

    /// <summary>Tries to bring the changes back, and does it when the person said so and nothing is in the way in any repository.</summary>
    Task<AgentWorkReturn> ReturnAsync(AgentWorkReturnRequest? request, CancellationToken cancellationToken = default);

    /// <summary>Takes the copies away. Without the person's word only those whose changes are committed.</summary>
    Task RemoveAsync(AgentWorkRemoveRequest? request, CancellationToken cancellationToken = default);

    Task ShowAsync(string? key, string? repo, CancellationToken cancellationToken = default);
}

public sealed class AgentBranchService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAgentWorkService work,
    AgentWorkspace workspace,
    AgentRunWorker worker,
    GitWorktrees git,
    DossierStore store,
    IStringLocalizer<SharedResource> localizer) : IAgentBranchService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Tens of thousands of files each: two at once only keep each other waiting.
    private static readonly SemaphoreSlim Making = new(1);

    // One person, one window: but a second press must not start the same thing again.
    private static readonly SemaphoreSlim Moving = new(1);

    public async Task<IReadOnlyDictionary<string, string>> CopiesAsync(string userId, string root, string key, CancellationToken cancellationToken = default) =>
        Folders(root, key, Read((await RowAsync(userId, key, cancellationToken))?.Branches, root, key));

    public async Task<IReadOnlyDictionary<string, string>> OpenAsync(string userId, string root, string key, IReadOnlyList<string> repos, CancellationToken cancellationToken = default)
    {
        var row = await RowAsync(userId, key, cancellationToken);
        var branches = Read(row?.Branches, root, key);
        foreach (var repo in repos.Where(x => !branches.Any(y => Same(y.Repo, x))))
        {
            await Making.WaitAsync(cancellationToken);
            try
            {
                branches.Add(await git.AddAsync(root, key, repo, cancellationToken));
            }
            finally
            {
                Making.Release();
            }

            if (row is null)
            {
                db.AgentIssues.Add(row = new AgentIssue { UserId = userId, IssueKey = key });
            }

            // After each: one that was made is known even when the next cannot be.
            row.Branches = JsonSerializer.Serialize(branches, Json);
            await db.SaveChangesAsync(CancellationToken.None);
        }

        return Folders(root, key, branches);
    }

    public async Task<IReadOnlyList<AgentWorkBranch>> GetAsync(string? key, CancellationToken cancellationToken = default)
    {
        var (root, row, branches, dossier) = await FindAsync(key, cancellationToken);
        var found = new List<AgentWorkBranch>();
        foreach (var branch in branches)
        {
            var files = await git.ChangesAsync(root, row.IssueKey, branch.Repo, cancellationToken);
            var left = await git.NotCommittedAsync(root, branch, cancellationToken);
            var isNewer = branch.Returned is not null && await git.IsNewerAsync(root, row.IssueKey, branch, files, cancellationToken);
            found.Add(new AgentWorkBranch(branch.Repo, GitWorktrees.FolderOf(root, row.IssueKey, branch.Repo), branch.From, files.Select(x => new AgentWorkBranchFile(x, InScope(dossier, branch.Repo, x))).ToList(),
                branch.Returned?.Branch, branch.Returned?.At, isNewer, left));
        }

        return found;
    }

    public async Task<AgentWorkReturn> ReturnAsync(AgentWorkReturnRequest? request, CancellationToken cancellationToken = default)
    {
        var (root, row, branches, dossier) = await FindAsync(request?.Key, cancellationToken);
        Free(row.IssueKey, branches);
        await Moving.WaitAsync(cancellationToken);
        try
        {
            var plans = new List<(IssueBranch Branch, ReturnPlan Plan)>();
            var repos = new List<AgentWorkReturnRepo>();
            foreach (var branch in branches)
            {
                var changes = await git.ChangesAsync(root, row.IssueKey, branch.Repo, cancellationToken);
                var picked = request?.Files is { } files ? files.FirstOrDefault(x => Same(x.Key, branch.Repo)).Value ?? [] : changes.Where(x => InScope(dossier, branch.Repo, x)).ToList();
                if (picked.Except(changes, StringComparer.Ordinal).Any())
                {
                    throw Fail("AgentWork.Error.Branch.Changed");
                }

                var plan = await git.PlanAsync(root, row.IssueKey, branch, picked, cancellationToken);
                plans.Add((branch, plan));
                repos.Add(new AgentWorkReturnRepo(branch.Repo, branch.From, plan.Into, plan.Problem, plan.Files, changes.Select(x => new AgentWorkBranchFile(x, InScope(dossier, branch.Repo, x))).ToList(), picked));
            }

            // All or none: half of a change is worse than a change that waits.
            var ready = plans.Where(x => x.Plan.Problem is null).ToList();
            if (request?.Apply != true || ready.Count == 0 || plans.Any(x => x.Plan.Problem is not (null or "none")))
            {
                return new AgentWorkReturn(false, repos);
            }

            foreach (var (branch, plan) in ready)
            {
                branches[branches.IndexOf(branch)] = await git.ReturnAsync(root, row.IssueKey, branch, plan, PatchOf(root, row.IssueKey, branch.Repo), cancellationToken);
                row.Branches = JsonSerializer.Serialize(branches, Json);
                await db.SaveChangesAsync(CancellationToken.None);
            }

            return new AgentWorkReturn(true, repos);
        }
        catch (GitWorktreeException ex)
        {
            throw Fail("AgentWork.Error.Branch." + ex.Problem, ex.Repo);
        }
        finally
        {
            Moving.Release();
        }
    }

    public async Task RemoveAsync(AgentWorkRemoveRequest? request, CancellationToken cancellationToken = default)
    {
        var (root, row, branches, _) = await FindAsync(request?.Key, cancellationToken);
        Free(row.IssueKey, []);
        await Moving.WaitAsync(cancellationToken);
        try
        {
            foreach (var branch in branches.ToList())
            {
                var files = await git.ChangesAsync(root, row.IssueKey, branch.Repo, cancellationToken);
                var isSafe = files.Count == 0 || (branch.Returned is not null && (await git.NotCommittedAsync(root, branch, cancellationToken)).Count == 0 && !await git.IsNewerAsync(root, row.IssueKey, branch, files, cancellationToken));
                if (!isSafe && request?.Anyway != true)
                {
                    throw Fail("AgentWork.Error.Branch.NotCommitted", branch.Repo);
                }

                await git.KeepAsync(root, row.IssueKey, branch, files, PatchOf(root, row.IssueKey, branch.Repo), cancellationToken);
                await git.RemoveAsync(root, row.IssueKey, branch, cancellationToken);
                branches.Remove(branch);
                row.Branches = branches.Count == 0 ? null : JsonSerializer.Serialize(branches, Json);
                await db.SaveChangesAsync(CancellationToken.None);
            }
        }
        catch (GitWorktreeException ex)
        {
            throw Fail("AgentWork.Error.Branch." + ex.Problem, ex.Repo);
        }
        finally
        {
            Moving.Release();
        }
    }

    public async Task ShowAsync(string? key, string? repo, CancellationToken cancellationToken = default)
    {
        var (root, row, branches, _) = await FindAsync(key, cancellationToken);
        if (branches.FirstOrDefault(x => Same(x.Repo, repo)) is not { } branch || !OperatingSystem.IsWindows())
        {
            throw Fail("AgentWork.Error.NotFound");
        }

        WindowsShell.RevealInExplorer(GitWorktrees.FolderOf(root, row.IssueKey, branch.Repo));
    }

    private async Task<(string Root, AgentIssue Row, List<IssueBranch> Branches, Dossier? Dossier)> FindAsync(string? key, CancellationToken cancellationToken)
    {
        var root = await work.GetWorkspaceAsync(cancellationToken) ?? throw Fail("AgentWork.Error.NoFolder");
        var row = await RowAsync(currentUser.UserId, key ?? string.Empty, cancellationToken) ?? new AgentIssue { IssueKey = string.Empty };
        return (root, row, Read(row.Branches, root, row.IssueKey), workspace.Read(root).Entries.FirstOrDefault(x => x.Dossier.Key == row.IssueKey)?.Dossier);
    }

    private Task<AgentIssue?> RowAsync(string userId, string key, CancellationToken cancellationToken) =>
        db.AgentIssues.FirstOrDefaultAsync(x => x.UserId == userId && x.IssueKey == key, cancellationToken);

    /// <summary>A copy somebody deleted by hand is none any more.</summary>
    private static List<IssueBranch> Read(string? text, string root, string key) =>
        text is null ? [] : (JsonSerializer.Deserialize<List<IssueBranch>>(text, Json) ?? []).Where(x => GitWorktrees.Exists(root, key, x.Repo)).ToList();

    private static Dictionary<string, string> Folders(string root, string key, IEnumerable<IssueBranch> branches) =>
        branches.ToDictionary(x => x.Repo, x => GitWorktrees.FolderOf(root, key, x.Repo), StringComparer.OrdinalIgnoreCase);

    private void Free(string key, IEnumerable<IssueBranch> branches)
    {
        if (worker.IsBusy(key) || branches.Any(x => worker.IsWritingIn(x.Repo)))
        {
            throw Fail("AgentWork.Error.Branch.Busy");
        }
    }

    private string PatchOf(string root, string key, string repo) => Path.Combine(
        store.StoreOf(workspace.Read(root).Entries.FirstOrDefault(x => x.Dossier.Key == key)?.Folder ?? GitWorktrees.FolderOf(root, key)),
        string.Create(CultureInfo.InvariantCulture, $"branch-{DateTime.Now:yyyyMMdd-HHmmss}-{repo}.patch"));

    /// <summary>Without a scope in the files nothing can be said to be outside of it.</summary>
    private static bool InScope(Dossier? dossier, string repo, string path) =>
        dossier is null || dossier.Scope.Count == 0 || dossier.Scope.Any(x => x.Kind == DossierPath.File && (x.Repo.Length == 0 || Same(x.Repo, repo)) && x.Path.Replace('\\', '/').Equals(path, StringComparison.OrdinalIgnoreCase));

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private AiUserException Fail(string key, params object[] values) => new(values.Length == 0 ? localizer[key].Value : localizer[key, values].Value);
}
