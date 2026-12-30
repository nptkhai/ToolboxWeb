using System.Diagnostics;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>Copies of an issue on a real repository in the temp folder, with line endings as Windows has them.</summary>
public sealed class GitWorktreesTests : IDisposable
{
    private const string Key = "ABC-1";
    private readonly string _root = Path.Combine(Directory.CreateTempSubdirectory("toolkit-wt-").FullName, "work");
    private readonly GitWorktrees _git = new();

    public GitWorktreesTests()
    {
        Write("a.cs", "one\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");
        Write("b.cs", "b\r\n");
        Write("old.cs", "old\r\n");
        Write(".gitignore", "packages/\r\nbin/\r\n");
        Write("packages/Lib/lib.dll", "the person's own");
        Git("init", "-q", "-b", "main");
        Git("config", "core.autocrlf", "true");
        // A hook of the repository must never run: this one would leave a file.
        Write(".git/hooks/post-checkout", "#!/bin/sh\ntouch \"$(git rev-parse --show-toplevel)/hook-ran\"\n");
        Commit("start");
    }

    private string Main => Path.Combine(_root, "app");
    private string Copy => GitWorktrees.FolderOf(_root, Key, "app");

    public void Dispose()
    {
        var parent = Path.GetDirectoryName(_root)!;
        GitWorktrees.Unlink(parent);
        foreach (var file in Directory.EnumerateFiles(parent, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(parent, recursive: true);
    }

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Main, path))!);
        File.WriteAllText(Path.Combine(Main, path), text);
    }

    private void InCopy(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Copy, path))!);
        File.WriteAllText(Path.Combine(Copy, path), text);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(Main, path));

    private string Git(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["-c", "user.name=x", "-c", "user.email=x@example.local", .. arguments]) { WorkingDirectory = Main, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var text = git.StandardOutput.ReadToEnd();
        var error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, error);
        return text.Trim();
    }

    private void Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "-m", message);
    }

    private Task<IssueBranch> AddAsync(string key = Key) => _git.AddAsync(_root, key, "app", CancellationToken.None);

    private async Task<ReturnPlan> PlanAsync(IssueBranch branch) => await _git.PlanAsync(_root, Key, branch, await _git.ChangesAsync(_root, Key, "app", CancellationToken.None), CancellationToken.None);

    private Task<IssueBranch> ReturnAsync(IssueBranch branch, ReturnPlan plan) => _git.ReturnAsync(_root, Key, branch, plan, Path.Combine(_root, "keep", "x.patch"), CancellationToken.None);

    private Task<IReadOnlyList<string>> LeftAsync(IssueBranch branch) => _git.NotCommittedAsync(_root, branch, CancellationToken.None);

    private Task RemoveAsync(IssueBranch branch) => _git.RemoveAsync(_root, Key, branch, CancellationToken.None);

    [Fact]
    public async Task Work_goes_from_the_copy_to_the_persons_branch_and_the_copy_away()
    {
        var head = Git("rev-parse", "HEAD");
        var branch = await AddAsync();
        Assert.Equal(("app", "main", head), (branch.Repo, branch.From, branch.Base));
        Assert.Equal("the person's own", File.ReadAllText(Path.Combine(Copy, "packages", "Lib", "lib.dll")));
        Assert.False(File.Exists(Path.Combine(Copy, "hook-ran")));
        Assert.Empty(await _git.ChangesAsync(_root, Key, "app", CancellationToken.None));

        InCopy("a.cs", "ONE\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");
        InCopy("Mới/tệp có dấu.cs", "new\r\n");
        InCopy("bin/out.dll", "built");
        File.Delete(Path.Combine(Copy, "old.cs"));
        // The person went on meanwhile: another line of the same file, committed, and an open change elsewhere.
        Write("a.cs", "one\r\ntwo\r\nthree\r\nfour\r\nFIVE\r\n");
        Commit("theirs");
        Write("b.cs", "open\r\n");

        var plan = await PlanAsync(branch);
        Assert.Equal((null, "main"), (plan.Problem, plan.Into));
        Assert.Equal(["Mới/tệp có dấu.cs", "a.cs", "old.cs"], plan.Files.Order(StringComparer.Ordinal).OrderBy(x => x[0] == 'M' ? 0 : 1));
        Assert.Equal("one\r\ntwo\r\nthree\r\nfour\r\nFIVE\r\n", Read("a.cs"));
        var before = Git("rev-parse", "HEAD");
        branch = await ReturnAsync(branch, plan);

        // Staged, not committed, and what was open is as it was.
        Assert.Equal(before, Git("rev-parse", "HEAD"));
        Assert.Equal("ONE\r\ntwo\r\nthree\r\nfour\r\nFIVE\r\n", Read("a.cs"));
        Assert.Equal(("new\r\n", "open\r\n", false, false), (Read("Mới/tệp có dấu.cs"), Read("b.cs"), File.Exists(Path.Combine(Main, "old.cs")), File.Exists(Path.Combine(Main, "bin", "out.dll"))));
        Assert.Equal("a.cs\nold.cs", Git("diff", "--cached", "--name-only", "--diff-filter=MD"));
        Assert.Equal("b.cs", Git("diff", "--name-only"));
        Assert.Contains("+ONE", File.ReadAllText(Path.Combine(_root, "keep", "x.patch")));
        Assert.Equal(3, (await LeftAsync(branch)).Count);
        Assert.Equal("none", (await PlanAsync(branch)).Problem);

        // Two commits, one of them after a correction by hand of a file that was committed before.
        Git("commit", "-q", "-m", "ABC-1 part", "--", "a.cs");
        Assert.Equal(2, (await LeftAsync(branch)).Count);
        Git("stash", "push", "-q", "--", "b.cs");
        Commit("ABC-1 rest");
        Write("a.cs", "corrected\r\n");
        Commit("later");
        Assert.Empty(await LeftAsync(branch));

        await RemoveAsync(branch);
        Assert.False(Directory.Exists(_root + GitWorktrees.Suffix));
        Assert.Equal("the person's own", Read("packages/Lib/lib.dll"));
        Assert.Equal("* main", Git("branch"));
        Assert.Single(Git("worktree", "list").Split('\n'));
    }

    [Fact]
    public async Task Nothing_is_touched_when_something_is_in_the_way()
    {
        var branch = await AddAsync();
        InCopy("a.cs", "ONE\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");
        InCopy("new.cs", "ai\r\n");

        Write("a.cs", "open\r\n");
        Write("new.cs", "the person's\r\n");
        var dirty = await PlanAsync(branch);
        Assert.Equal("dirty", dirty.Problem);
        Assert.Equal(["a.cs", "new.cs"], dirty.Files);
        Assert.Equal(("open\r\n", "the person's\r\n"), (Read("a.cs"), Read("new.cs")));

        File.Delete(Path.Combine(Main, "new.cs"));
        Write("a.cs", "uno\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");
        Commit("same line");
        var conflict = await PlanAsync(branch);
        Assert.Equal("conflict", conflict.Problem);
        Assert.Equal(["a.cs"], conflict.Files);
        Assert.Empty(Git("status", "--porcelain"));

        // Planned, and then somebody writes: git refuses the whole of it.
        InCopy("a.cs", "one\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");
        var plan = await PlanAsync(branch);
        Assert.Null(plan.Problem);
        Write("new.cs", "in between\r\n");
        await Assert.ThrowsAsync<GitWorktreeException>(() => ReturnAsync(branch, plan));
        Assert.Equal("in between\r\n", Read("new.cs"));
    }

    [Fact]
    public async Task Newer_work_replaces_what_was_brought_back_but_not_what_the_person_changed()
    {
        var branch = await AddAsync();
        InCopy("a.cs", "first\r\n");
        InCopy("new.cs", "first\r\n");
        branch = await ReturnAsync(branch, await PlanAsync(branch));
        async Task<bool> NewerAsync() => await _git.IsNewerAsync(_root, Key, branch, await _git.ChangesAsync(_root, Key, "app", CancellationToken.None), CancellationToken.None);
        Assert.False(await NewerAsync());

        InCopy("a.cs", "second\r\n");
        File.Delete(Path.Combine(Copy, "new.cs"));
        Assert.True(await NewerAsync());
        branch = await ReturnAsync(branch, await PlanAsync(branch));
        Assert.Equal(("second\r\n", false), (Read("a.cs"), File.Exists(Path.Combine(Main, "new.cs"))));
        Assert.Equal("M  a.cs", Git("status", "--porcelain"));

        Write("a.cs", "the person's\r\n");
        InCopy("a.cs", "third\r\n");
        Assert.Equal("dirty", (await PlanAsync(branch)).Problem);
        Assert.Equal("the person's\r\n", Read("a.cs"));

        // Thrown away by the person: it can be brought back again.
        Git("reset", "-q", "--hard");
        branch = await ReturnAsync(branch, await PlanAsync(branch));
        Assert.Equal("third\r\n", Read("a.cs"));
    }

    [Fact]
    public async Task A_name_or_a_folder_with_work_of_somebody_is_left_alone()
    {
        var branch = await AddAsync();
        InCopy("a.cs", "work\r\n");
        Assert.Equal("branch", (await Assert.ThrowsAsync<GitWorktreeException>(() => AddAsync())).Problem);
        Assert.True(File.Exists(Path.Combine(Copy, "a.cs")));

        // Committed in the copy by hand: the branch holds something now.
        Git("-C", Copy, "commit", "-q", "-am", "by hand");
        Assert.Equal("moved", (await Assert.ThrowsAsync<GitWorktreeException>(() => RemoveAsync(branch))).Problem);
        Assert.True(Directory.Exists(Copy));
        GitWorktrees.Unlink(Copy);
        Git("worktree", "remove", "--force", Copy);
        Assert.Equal("branch", (await Assert.ThrowsAsync<GitWorktreeException>(() => AddAsync())).Problem);

        // A branch that is left over with nothing on it, and a copy that was never finished.
        Git("branch", "ai/ABC-2", "main");
        var second = await AddAsync("ABC-2");
        Git("worktree", "lock", GitWorktrees.FolderOf(_root, "ABC-2", "app"));
        Assert.Equal(second.Base, (await AddAsync("ABC-2")).Base);
    }

    [Fact]
    public async Task On_another_branch_only_the_issues_own_changes_come_along()
    {
        Git("switch", "-q", "-c", "dev");
        Write("dev.cs", "dev\r\n");
        Commit("only on dev");
        var branch = await AddAsync();
        InCopy("b.cs", "fixed\r\n");
        Git("switch", "-q", "main");
        var plan = await PlanAsync(branch);
        Assert.Equal((null, "main", "dev"), (plan.Problem, plan.Into, branch.From));
        Assert.Equal(["b.cs"], plan.Files);
        branch = await ReturnAsync(branch, plan);
        Assert.False(File.Exists(Path.Combine(Main, "dev.cs")));
        Commit("fix");
        Assert.Empty(await LeftAsync(branch));
    }
}
