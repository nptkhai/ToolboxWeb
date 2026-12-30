using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>A repository's own working copy for one issue: a git worktree on a branch of its own.</summary>
/// <param name="From">The branch the person was on when it was made; empty for none.</param>
/// <param name="Base">The commit it was made from. The AI never commits, so its branch stays there.</param>
/// <param name="Returned">When its changes were last brought to the person's own copy; null before.</param>
public sealed record IssueBranch(string Repo, string From, string Base, ReturnedWork? Returned = null);

/// <param name="Head">The commit the person's copy stood on.</param>
/// <param name="Tree">What was staged on top of it.</param>
/// <param name="Work">Everything the copy had then, picked or not.</param>
public sealed record ReturnedWork(string Branch, string Head, string Tree, string Work, DateTime At);

/// <summary>What bringing the changes of one copy back would do.</summary>
/// <param name="Into">The branch the person is on now.</param>
/// <param name="Problem">
/// Null when it can be done, else why not: "conflict" (the branch changed the same lines), "dirty" (the
/// files have open changes there), "busy" (git is in the middle of something) or "none" (nothing to bring).
/// </param>
/// <param name="Files">The files it touches; with a problem, the ones in the way.</param>
internal sealed record ReturnPlan(string Into, string Head, string From, string Tree, string? Problem, IReadOnlyList<string> Files);

/// <param name="problem">"branch" (its name is taken by other work), "failed" or "moved" (its branch has commits).</param>
public sealed class GitWorktreeException(string problem, string repo) : Exception($"{repo}: {problem}")
{
    public string Problem { get; } = problem;
    public string Repo { get; } = repo;
}

/// <summary>
/// The only place that writes with git (docs/knowledge/ai-work.md, "Copies of an issue"): makes a
/// working copy per issue next to the work folder, brings its changes back staged and not committed,
/// and takes the copy away. It makes no commit on any branch, never pushes, never touches a file of the
/// person's copy that has open changes, and runs none of the repository's own hooks.
/// </summary>
public sealed class GitWorktrees
{
    /// <summary>"D:\Gitlab" keeps its copies in "D:\Gitlab.wt".</summary>
    public const string Suffix = ".wt";
    private const string Prefix = "ai/";

    // Not in git, and too much to have twice: linked to the ones of the person's copy.
    // shortcut: only right in the repository; look deeper when one keeps them elsewhere.
    private static readonly string[] Linked = ["packages", "node_modules"];

    // An index of this size stands for some 40,000 files. Measured 2026-12-30: 18,600 files took 19 seconds, 60,800 took 6.5 minutes.
    private const long HugeIndex = 5_000_000;

    private static readonly string[] Quiet =
    [
        "-c", "core.hooksPath=" + Path.Combine(Path.GetTempPath(), "toolkit-no-hooks"), "-c", "core.fsmonitor=false", "-c", "core.quotePath=false", "-c", "color.ui=false",
        "-c", "core.longpaths=true", "-c", "checkout.workers=8", "-c", "user.name=Toolkit", "-c", "user.email=toolkit@localhost"
    ];

    public static string BranchOf(string key) => Prefix + key;

    public static string FolderOf(string root, string key) => Path.Combine(Path.TrimEndingDirectorySeparator(root) + Suffix, key);

    public static string FolderOf(string root, string key, string repo) => Path.Combine(FolderOf(root, key), repo);

    public static bool Exists(string root, string key, string repo) => File.Exists(Path.Combine(FolderOf(root, key, repo), ".git"));

    /// <summary>Whether a copy per issue is too much for this repository.</summary>
    public static bool IsHuge(string repository) => new FileInfo(Path.Combine(repository, ".git", "index")) is { Exists: true, Length: > HugeIndex };

    /// <summary>Makes the copy of a repository for an issue.</summary>
    public async Task<IssueBranch> AddAsync(string root, string key, string repo, CancellationToken cancellationToken)
    {
        var (main, copy, branch) = (Path.Combine(root, repo), FolderOf(root, key, repo), BranchOf(key));
        var head = await NeedAsync(main, repo, ["rev-parse", "--verify", "HEAD"], cancellationToken);
        if (Directory.Exists(copy))
        {
            // Toolkit was closed while it was made: git says so, and nobody has worked in it.
            var place = File.Exists(Path.Combine(copy, ".git")) ? await TextAsync(copy, ["rev-parse", "--absolute-git-dir"], cancellationToken) : null;
            var isHalf = place is null ? !Directory.EnumerateFileSystemEntries(copy).Any() : File.Exists(Path.Combine(place, "locked"));
            if (!isHalf)
            {
                throw new GitWorktreeException("branch", repo);
            }

            await TakeAwayAsync(main, copy, force: 2, cancellationToken);
        }

        // A name left over from before may be used again only when nothing hangs on it.
        var old = await TextAsync(main, ["rev-parse", "--verify", "--quiet", "refs/heads/" + branch], cancellationToken);
        if (old is not null && (await RunAsync(main, ["merge-base", "--is-ancestor", old, head], cancellationToken)).ExitCode != 0)
        {
            throw new GitWorktreeException("branch", repo);
        }

        var from = await TextAsync(main, ["symbolic-ref", "--short", "--quiet", "HEAD"], cancellationToken) ?? string.Empty;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await NeedAsync(main, repo, ["worktree", "add", "-q", "--force", "--no-track", "-B", branch, copy, head], cancellationToken);
            foreach (var name in Linked)
            {
                var target = Path.Combine(main, name);
                if (Directory.Exists(target) && !Path.Exists(Path.Combine(copy, name)) && (await RunAsync(copy, ["check-ignore", "-q", name + "/x"], cancellationToken)).ExitCode == 0)
                {
                    await LinkAsync(copy, name, target, cancellationToken);
                }
            }

            return new IssueBranch(repo, from, head);
        }
        catch
        {
            await TakeAwayAsync(main, copy, force: 2, CancellationToken.None);
            await RunAsync(main, ["update-ref", "-d", "refs/heads/" + branch, head], CancellationToken.None);
            throw;
        }
    }

    /// <summary>What the copy has that its commit has not, with '/' in the paths.</summary>
    public async Task<IReadOnlyList<string>> ChangesAsync(string root, string key, string repo, CancellationToken cancellationToken) =>
        Split(await NeedAsync(FolderOf(root, key, repo), repo, ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames"], cancellationToken)).Where(x => x.Length > 3).Select(x => x[3..]).ToList();

    /// <summary>Tries it without touching the person's copy.</summary>
    /// <param name="files">The files of the copy to bring back.</param>
    internal async Task<ReturnPlan> PlanAsync(string root, string key, IssueBranch branch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var (repo, main) = (branch.Repo, Path.Combine(root, branch.Repo));
        var head = await NeedAsync(main, repo, ["rev-parse", "--verify", "HEAD"], cancellationToken);
        var into = await TextAsync(main, ["symbolic-ref", "--short", "--quiet", "HEAD"], cancellationToken) ?? string.Empty;
        ReturnPlan Not(string problem, IReadOnlyList<string> names) => new(into, head, head, string.Empty, problem, names);
        if (files.Count == 0)
        {
            return Not("none", []);
        }

        var tree = await TreeAsync(root, key, branch, files, cancellationToken);
        // A commit that no branch knows, only so that git can merge it.
        var work = await NeedAsync(main, repo, ["commit-tree", tree, "-p", branch.Base, "-m", "Toolkit: " + key], cancellationToken);
        var merged = await RunAsync(main, ["merge-tree", "--write-tree", "--no-messages", "--name-only", "-z", "--merge-base=" + branch.Base, head, work], cancellationToken);
        var said = Split(merged.Text);
        if (merged.ExitCode == 1)
        {
            return Not("conflict", said.Skip(1).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList());
        }

        if (merged.ExitCode != 0 || said.Count == 0)
        {
            throw new GitWorktreeException("failed", repo);
        }

        ReturnPlan? refused = null;
        // What was brought back before and is not committed yet may be replaced by what is newer.
        foreach (var from in branch.Returned is { } before && before.Head == head ? new[] { before.Tree, head } : [head])
        {
            // "A\0path\0M\0path": what is new has to be known apart, git does not know a file lying there.
            var parts = Split(await NeedAsync(main, repo, ["diff-tree", "-r", "--no-renames", "--name-status", "-z", from, said[0]], cancellationToken));
            var touched = parts.Where((_, n) => n % 2 == 1).ToList();
            if (touched.Count == 0)
            {
                return Not("none", []);
            }

            var open = await OpenAsync(main, repo, from, touched, parts.Where((_, n) => n % 2 == 1 && parts[n - 1] == "A"), cancellationToken);
            if (open.Count == 0 && (await RunAsync(main, ["read-tree", "-m", "-u", "-n", from, said[0]], cancellationToken)).ExitCode == 0)
            {
                return new ReturnPlan(into, head, from, said[0], null, touched);
            }

            refused = Not(open.Count > 0 ? "dirty" : "busy", open);
        }

        return refused!;
    }

    /// <summary>Does what was planned: the changes stand staged in the person's copy. Git refuses the whole of it when a file changed since.</summary>
    /// <param name="patch">Where the same changes are kept as a patch.</param>
    internal async Task<IssueBranch> ReturnAsync(string root, string key, IssueBranch branch, ReturnPlan plan, string patch, CancellationToken cancellationToken)
    {
        var (repo, main) = (branch.Repo, Path.Combine(root, branch.Repo));
        Directory.CreateDirectory(Path.GetDirectoryName(patch)!);
        await NeedAsync(main, repo, ["diff-tree", "-p", "--binary", "--output=" + patch, plan.Head, plan.Tree], cancellationToken);
        if (await NeedAsync(main, repo, ["rev-parse", "--verify", "HEAD"], cancellationToken) != plan.Head)
        {
            throw new GitWorktreeException("failed", repo);
        }

        var all = await TreeAsync(root, key, branch, await ChangesAsync(root, key, repo, cancellationToken), cancellationToken);
        // From here on it is not stopped half-way.
        await RunAsync(main, ["update-index", "-q", "--refresh"], CancellationToken.None);
        await NeedAsync(main, repo, ["read-tree", "-m", "-u", plan.From, plan.Tree], CancellationToken.None);
        return branch with { Returned = new ReturnedWork(plan.Into, plan.Head, plan.Tree, all, DateTime.UtcNow) };
    }

    /// <summary>Whether the copy was worked on after its changes were brought back.</summary>
    public async Task<bool> IsNewerAsync(string root, string key, IssueBranch branch, IReadOnlyList<string> files, CancellationToken cancellationToken) =>
        branch.Returned?.Work != await TreeAsync(root, key, branch, files, cancellationToken);

    /// <summary>Writes everything the copy has as a patch, before it is taken away.</summary>
    public async Task KeepAsync(string root, string key, IssueBranch branch, IReadOnlyList<string> files, string patch, CancellationToken cancellationToken)
    {
        if (files.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(patch)!);
            var tree = await TreeAsync(root, key, branch, files, cancellationToken);
            await NeedAsync(FolderOf(root, key, branch.Repo), branch.Repo, ["diff-tree", "-p", "--binary", "--output=" + patch, branch.Base, tree], cancellationToken);
        }
    }

    /// <summary>The files that were brought back and are in no commit as they were; empty when all are.</summary>
    public async Task<IReadOnlyList<string>> NotCommittedAsync(string root, IssueBranch branch, CancellationToken cancellationToken)
    {
        var (repo, main) = (branch.Repo, Path.Combine(root, branch.Repo));
        if (branch.Returned is not { } back)
        {
            return [];
        }

        var wanted = Raw(await NeedAsync(main, repo, ["diff-tree", "-r", "--raw", "--no-abbrev", "--no-renames", "-z", back.Head, back.Tree], cancellationToken));
        var since = "--since=" + back.At.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        var made = Raw(await NeedAsync(main, repo, ["log", "--branches", "HEAD", "--not", back.Head, since, "--format=", "--raw", "--no-abbrev", "--no-renames", "-z"], cancellationToken)).ToHashSet();
        return wanted.Where(x => !made.Contains(x)).Select(x => x.Path).ToList();
    }

    /// <summary>Takes a copy and its branch away. What is in it is lost: whether it may be is asked before.</summary>
    public async Task RemoveAsync(string root, string key, IssueBranch branch, CancellationToken cancellationToken)
    {
        var (main, copy, name) = (Path.Combine(root, branch.Repo), FolderOf(root, key, branch.Repo), "refs/heads/" + BranchOf(key));
        var tip = await TextAsync(main, ["rev-parse", "--verify", "--quiet", name], cancellationToken);
        if (tip is not null && tip != branch.Base)
        {
            // Somebody committed in the copy: that is not Toolkit's to throw away.
            throw new GitWorktreeException("moved", branch.Repo);
        }

        await TakeAwayAsync(main, copy, force: 1, cancellationToken);
        if (Directory.Exists(copy))
        {
            throw new GitWorktreeException("failed", branch.Repo);
        }

        await RunAsync(main, ["update-ref", "-d", name, branch.Base], cancellationToken);
        foreach (var folder in new[] { FolderOf(root, key), Path.GetDirectoryName(FolderOf(root, key))! })
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
    }

    // ------------------------------------------------------------------ the parts

    /// <summary>Links first, and by themselves: whoever deletes through one deletes the person's own packages.</summary>
    private static async Task TakeAwayAsync(string main, string copy, int force, CancellationToken cancellationToken)
    {
        Unlink(copy);
        await RunAsync(main, ["worktree", "remove", .. Enumerable.Repeat("--force", force), copy], cancellationToken);
        if (Directory.Exists(copy))
        {
            // What git left: files it does not know, or a copy that was never finished.
            Unlink(copy);
            foreach (var file in new DirectoryInfo(copy).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                file.Attributes = FileAttributes.Normal;
            }

            try
            {
                Directory.Delete(copy, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A program still has a file of it open; the caller sees that it is there.
            }
        }
    }

    internal static void Unlink(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateDirectories())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                // Not recursive: the link goes, what it points to stays.
                entry.Delete();
            }
            else if (entry.Name != ".git")
            {
                Unlink(entry.FullName);
            }
        }
    }

    /// <summary>A junction needs no rights, unlike a symbolic link.</summary>
    private static async Task LinkAsync(string copy, string name, string target, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(copy, name), target);
            return;
        }

        // cmd reads these signs even between quotes; the build then says what is missing.
        if (target.IndexOfAny(['%', '&', '^', '!', '|', '<', '>']) < 0)
        {
            await CliProcess.RunAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/c", "mklink", "/J", name, target], null, copy, null, cancellationToken);
        }
    }

    /// <summary>The copy's commit with the picked files as they are now. With an index of its own, so that the copy's stays.</summary>
    private static async Task<string> TreeAsync(string root, string key, IssueBranch branch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var copy = FolderOf(root, key, branch.Repo);
        var index = Path.Combine(Path.GetTempPath(), "toolkit-index-" + Guid.NewGuid().ToString("N"));
        var own = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
        try
        {
            await NeedAsync(copy, branch.Repo, ["read-tree", branch.Base], cancellationToken, own);
            if (files.Count > 0)
            {
                await NeedAsync(copy, branch.Repo, ["--literal-pathspecs", "add", "-A", "--pathspec-from-file=-", "--pathspec-file-nul"], cancellationToken, own, string.Join('\0', files));
            }

            return await NeedAsync(copy, branch.Repo, ["write-tree"], cancellationToken, own);
        }
        finally
        {
            File.Delete(index);
        }
    }

    /// <summary>Which of the files are not as they are in the tree: changed there, or lying there unknown to git.</summary>
    private static async Task<IReadOnlyList<string>> OpenAsync(string main, string repo, string tree, IReadOnlyList<string> files, IEnumerable<string> added, CancellationToken cancellationToken)
    {
        // Compared as a whole and cut afterwards: many paths do not fit on a command line.
        var touched = files.ToHashSet(StringComparer.Ordinal);
        var changed = Split(await NeedAsync(main, repo, ["diff-index", "--name-only", "--no-renames", "-z", tree], cancellationToken)).Where(touched.Contains).ToHashSet(StringComparer.Ordinal);
        if (changed.Count > 0)
        {
            // "diff-index" goes by time stamps where its index is stale.
            await RunAsync(main, ["update-index", "-q", "--refresh"], cancellationToken);
            changed = Split(await NeedAsync(main, repo, ["diff-index", "--name-only", "--no-renames", "-z", tree], cancellationToken)).Where(touched.Contains).ToHashSet(StringComparer.Ordinal);
        }

        changed.UnionWith(added.Where(x => Path.Exists(Path.Combine(main, x.Replace('/', Path.DirectorySeparatorChar)))));
        return changed.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>":100644 100644 old new M\0path\0" → path and its new content.</summary>
    private static List<(string Path, string Blob)> Raw(string text)
    {
        var parts = text.Split('\0');
        var found = new List<(string, string)>();
        for (var i = 0; i + 1 < parts.Length; i++)
        {
            if (parts[i].TrimStart('\n') is { Length: > 0 } line && line[0] == ':' && line.Split(' ') is { Length: 5 } fields)
            {
                found.Add((parts[++i], fields[3]));
            }
        }

        return found;
    }

    private static List<string> Split(string text) => text.Split('\0').Select(x => x.Trim('\n')).Where(x => x.Length > 0).ToList();

    private static async Task<string?> TextAsync(string folder, IEnumerable<string> arguments, CancellationToken cancellationToken) =>
        await RunAsync(folder, arguments, cancellationToken) is { ExitCode: 0 } output && output.Text.Trim() is { Length: > 0 } text ? text : null;

    private static async Task<string> NeedAsync(string folder, string repo, IEnumerable<string> arguments, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? environment = null, string? input = null) =>
        await RunAsync(folder, arguments, cancellationToken, environment, input) is { ExitCode: 0 } output ? output.Text.Trim('\n') : throw new GitWorktreeException("failed", repo);

    private static Task<CliOutput> RunAsync(string folder, IEnumerable<string> arguments, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? environment = null, string? input = null) =>
        CliProcess.RunAsync(GitReader.Program ?? throw new AiException(AiErrorKind.CliMissing), Quiet.Concat(arguments), input, folder, null, cancellationToken, environment);
}
