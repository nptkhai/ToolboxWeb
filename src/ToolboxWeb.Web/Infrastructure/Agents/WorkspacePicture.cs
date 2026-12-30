using System.Collections.Concurrent;
using System.Security.Cryptography;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>A repository at one moment: its commit and branch, and every file that differs from the commit.</summary>
/// <param name="Head">Commit, branch and stash together; another text means git moved something.</param>
/// <param name="Files">Path (with /) → '?' or 't' (<see cref="GitStatus"/>), a space and a mark of its content.</param>
public sealed record RepositoryPicture(string Head, IReadOnlyDictionary<string, string> Files);

/// <param name="Repos">Null for a repository git could not read.</param>
/// <param name="Tasks">Every file of TASK and right in the work folder: path from there → size and time.</param>
/// <param name="Copies">The issue's own copies of repositories (<see cref="GitWorktrees"/>), by the name of the repository.</param>
public sealed record WorkspacePicture(IReadOnlyDictionary<string, RepositoryPicture?> Repos, IReadOnlyDictionary<string, string> Tasks, IReadOnlyDictionary<string, RepositoryPicture?> Copies);

/// <param name="Place">"scope", "outside" (a repository), "issue" (the issue's own folder), "rules" (what all issues share), "other" (another issue's folder) or "unsure" (a repository where another run or the person was at work too).</param>
/// <param name="Change">"changed", "added", "deleted", "undone" (an open change of before is gone), or "git" for a commit, branch or stash that moved.</param>
/// <param name="Named">A command of the run names the file, so the run most likely changed it.</param>
public sealed record WorkspaceChange(string Repo, string Path, string Place, string Change, bool Named);

/// <summary>
/// What a run really changed, whatever it used for it: the work folder before and after are held
/// against each other. Other people and programs work there too, so a change here is one that
/// happened during the run; it is reported, never undone.
/// </summary>
public sealed class WorkspacePictures(IGitReader git)
{
    private const int MaxHashed = 20_000_000;

    /// <param name="copies">Repository → folder of the issue's own copy.</param>
    public async Task<WorkspacePicture> TakeAsync(string root, IReadOnlyDictionary<string, string> copies, CancellationToken cancellationToken)
    {
        var repos = new ConcurrentDictionary<string, RepositoryPicture?>(StringComparer.OrdinalIgnoreCase);
        var own = new ConcurrentDictionary<string, RepositoryPicture?>(StringComparer.OrdinalIgnoreCase);
        var reading = Parallel.ForEachAsync(AgentWorkspace.PlacesOf(root).Repos.Select(x => (Name: x, Folder: Path.Combine(root, x), To: repos)).Concat(copies.Select(x => (Name: x.Key, Folder: x.Value, To: own))), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellationToken },
            async (repo, token) => repo.To[repo.Name] = await RepositoryAsync(repo.Folder, token));
        var tasks = Task.Run(() => Files(root), cancellationToken);
        await Task.WhenAll(reading, tasks);
        return new WorkspacePicture(repos, tasks.Result, own);
    }

    private async Task<RepositoryPicture?> RepositoryAsync(string folder, CancellationToken cancellationToken)
    {
        if (await git.StatusAsync(folder, cancellationToken) is not { } status)
        {
            return null;
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, code) in status.Files)
        {
            files[path] = $"{code} {Mark(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)))}";
        }

        return new RepositoryPicture(status.Head, files);
    }

    private static string Mark(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return "-";
            }

            if (file.Length > MaxHashed)
            {
                return $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "?";
        }
    }

    // Size and time come with the listing: tens of thousands of schema files take a second.
    private static Dictionary<string, string> Files(string root)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(FileInfo file) => files[Path.GetRelativePath(root, file.FullName)] = $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(root).EnumerateFiles())
        {
            Add(file);
        }

        var tasks = new DirectoryInfo(Path.Combine(root, AgentWorkspace.TaskFolder));
        foreach (var file in tasks.Exists ? tasks.EnumerateFiles("*", options) : [])
        {
            Add(file);
        }

        return files;
    }

    /// <param name="scope">The approved files: repository and path.</param>
    /// <param name="issueFolder">The issue's folder, from the work folder on.</param>
    /// <param name="commands">The texts of the run's shell commands.</param>
    /// <param name="isShared">Another run was at work at the same time.</param>
    public static IReadOnlyList<WorkspaceChange> Compare(WorkspacePicture before, WorkspacePicture after, IReadOnlyList<DossierPath> scope, string issueFolder, IReadOnlyList<string> commands, bool isShared = false)
    {
        var changes = new List<WorkspaceChange>();
        bool Named(string path) => Path.GetFileName(path.Replace('/', '\\')) is { Length: > 0 } name && commands.Any(x => x.Contains(name, StringComparison.OrdinalIgnoreCase));
        foreach (var (repo, now, own) in after.Copies.Select(x => (x.Key, x.Value, true)).Concat(after.Repos.Select(x => (x.Key, x.Value, false))).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (now is null || !(own ? before.Copies : before.Repos).TryGetValue(repo, out var old) || old is null)
            {
                continue;
            }

            // The person goes on in their own copy while the AI works in the issue's: only what a command names is held against the run.
            var isUnsure = !own && (isShared || after.Copies.ContainsKey(repo));
            if (old.Head != now.Head)
            {
                changes.Add(new WorkspaceChange(repo, string.Empty, isUnsure ? "unsure" : "outside", "git", commands.Any(x => x.Contains("git", StringComparison.OrdinalIgnoreCase))));
            }

            foreach (var path in old.Files.Keys.Union(now.Files.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                var (was, state) = (old.Files.GetValueOrDefault(path), now.Files.GetValueOrDefault(path));
                // "git add" of a new file changes how git calls it, not what is in it. After a commit its files are open changes no more.
                if (was?[2..] == state?[2..] || (state is null && old.Head != now.Head))
                {
                    continue;
                }

                var inScope = (own || !after.Copies.ContainsKey(repo)) && scope.Any(x => x.Kind == DossierPath.File && (x.Repo.Length == 0 || x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)) && x.Path.Replace('\\', '/').Equals(path, StringComparison.OrdinalIgnoreCase));
                changes.Add(new WorkspaceChange(repo, path, inScope ? "scope" : isUnsure && !Named(path) ? "unsure" : "outside", state is null ? "undone" : state.EndsWith(" -", StringComparison.Ordinal) ? "deleted" : state.StartsWith('?') ? "added" : "changed", Named(path)));
            }
        }

        foreach (var path in before.Tasks.Keys.Union(after.Tasks.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var (was, state) = (before.Tasks.GetValueOrDefault(path), after.Tasks.GetValueOrDefault(path));
            if (was != state)
            {
                changes.Add(new WorkspaceChange(string.Empty, path, PlaceOf(path, issueFolder), was is null ? "added" : state is null ? "deleted" : "changed", Named(path)));
            }
        }

        return changes;
    }

    private static string PlaceOf(string path, string issueFolder)
    {
        if (FilePathGuard.IsInside(Path.Combine("C:\\", issueFolder), Path.Combine("C:\\", path)))
        {
            return "issue";
        }

        var parts = path.Split('\\', '/');
        return parts.Length > 2 && (DossierReader.IsKey(parts[1]) || (parts.Length > 4 && parts[1].Equals("issues", StringComparison.OrdinalIgnoreCase) && DossierReader.IsKey(parts[3]))) ? "other" : "rules";
    }
}
