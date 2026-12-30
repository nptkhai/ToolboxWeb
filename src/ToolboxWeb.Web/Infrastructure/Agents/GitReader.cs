using System.Globalization;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <param name="Kind">"+", "-", "@" (where the lines stand) or " ".</param>
public sealed record GitLine(string Kind, string Text);

/// <param name="Change">"added", "deleted", "renamed" or "changed".</param>
/// <param name="Cut">More lines than are shown.</param>
public sealed record GitFile(string Path, string Change, int Added, int Removed, bool Binary, bool Cut, IReadOnlyList<GitLine> Lines);

public sealed record GitCommit(string Hash, DateTime At, string Subject, IReadOnlyList<GitFile> Files);

/// <param name="Branch">Null when the folder is no repository git can read.</param>
public sealed record GitChanges(string? Branch, IReadOnlyList<GitFile> Files, IReadOnlyList<GitCommit> Commits);

/// <param name="Head">Commit, branch and number of stashes in one text.</param>
/// <param name="Files">Files that differ from the commit, with '?' for one git does not know and 't' for the others.</param>
public sealed record GitStatus(string Head, IReadOnlyDictionary<string, char> Files);

public interface IGitReader
{
    /// <summary>What is not committed yet in the named files, and the last commits whose message names the issue.</summary>
    Task<GitChanges> ReadAsync(string repository, IReadOnlyList<string> files, string issueKey, CancellationToken cancellationToken);

    /// <summary>Where the repository stands and every file that differs from its commit; ignored files are left out. Null when git cannot read it.</summary>
    Task<GitStatus?> StatusAsync(string repository, CancellationToken cancellationToken);
}

/// <summary>
/// Reads a repository with the person's own git. Only commands that read, without the locks git takes
/// to refresh its index, and without the programs a repository may name for its diffs, so looking at
/// a change never touches the working copy.
/// </summary>
public sealed partial class GitReader : IGitReader
{
    private const int MaxLines = 1200;
    private const int MaxCommits = 10;
    private const char Field = '\u001f';
    private const char Record = '\u001e';

    private static readonly string[] Quiet = ["--no-optional-locks", "--literal-pathspecs", "-c", "core.fsmonitor=false", "-c", "core.quotePath=false", "-c", "color.ui=false"];
    private static readonly string[] Diff = ["--no-ext-diff", "--no-textconv", "--no-color", "-M", "-U3"];

    private static readonly Lazy<string?> Found = new(Find);

    /// <summary>The person's own git; null without one.</summary>
    internal static string? Program => Found.Value;

    public async Task<GitChanges> ReadAsync(string repository, IReadOnlyList<string> files, string issueKey, CancellationToken cancellationToken)
    {
        if (Program is null)
        {
            throw new AiException(AiErrorKind.CliMissing);
        }

        var branch = await RunAsync(repository, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken);
        if (branch is null)
        {
            return new GitChanges(null, [], []);
        }

        var working = WorkingAsync(repository, files, cancellationToken);
        var commits = CommitsAsync(repository, issueKey, cancellationToken);
        await Task.WhenAll(working, commits);
        return new GitChanges(branch.Trim(), working.Result, commits.Result);
    }

    public async Task<GitStatus?> StatusAsync(string repository, CancellationToken cancellationToken) =>
        Program is null ? null : await RunAsync(repository, ["status", "--porcelain=v2", "--branch", "--show-stash", "-z", "--untracked-files=all", "--no-renames"], cancellationToken) is { } text ? ParseStatus(text) : null;

    /// <summary>Reads "status --porcelain=v2 -z --no-renames".</summary>
    internal static GitStatus ParseStatus(string text)
    {
        var head = new List<string>();
        var files = new Dictionary<string, char>(StringComparer.Ordinal);
        foreach (var record in text.Split('\0').Select(x => x.TrimStart('\n')).Where(x => x.Length > 2))
        {
            if (record[0] == '#')
            {
                if (record.StartsWith("# branch.oid", StringComparison.Ordinal) || record.StartsWith("# branch.head", StringComparison.Ordinal) || record.StartsWith("# stash", StringComparison.Ordinal))
                {
                    head.Add(record[2..]);
                }
            }
            else if (record[0] == '?')
            {
                files[record[2..]] = '?';
            }
            else if (record[0] is '1' or 'u' && record.Split(' ', record[0] == '1' ? 9 : 11) is { } parts && parts.Length == (record[0] == '1' ? 9 : 11))
            {
                files[parts[^1]] = 't';
            }
        }

        return new GitStatus(string.Join("; ", head), files);
    }

    private async Task<IReadOnlyList<GitFile>> WorkingAsync(string repository, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return [];
        }

        var paths = files.Select(x => x.Replace('\\', '/')).ToList();
        var changed = Parse(await RunAsync(repository, ["diff", "HEAD", .. Diff, "--", .. paths], cancellationToken) ?? string.Empty).ToList();
        // A new file is in no diff until it is added.
        var fresh = await RunAsync(repository, ["ls-files", "--others", "--exclude-standard", "-z", "--", .. paths], cancellationToken) ?? string.Empty;
        foreach (var path in fresh.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim('\n')).Where(x => x.Length > 0).Take(50))
        {
            changed.Add(NewFile(repository, path));
        }

        return changed;
    }

    private async Task<IReadOnlyList<GitCommit>> CommitsAsync(string repository, string issueKey, CancellationToken cancellationToken)
    {
        var log = await RunAsync(repository, ["log", "HEAD", "--no-merges", "-F", "--grep=" + issueKey, "--since=12.months", "-n", "40", $"--format=%H{Field}%aI{Field}%s{Field}%b{Record}"], cancellationToken) ?? string.Empty;
        // "ABC-24" is also found in "ABC-2484". Merges are left out: they bring the work of other issues along.
        var name = new Regex($@"(?<![A-Za-z0-9]){Regex.Escape(issueKey)}(?!\d)", RegexOptions.IgnoreCase);
        var found = log.Split(Record).Select(x => x.Trim('\n').Split(Field)).Where(x => x.Length == 4 && (name.IsMatch(x[2]) || name.IsMatch(x[3]))).Take(MaxCommits).ToList();
        var commits = new List<GitCommit>();
        foreach (var commit in found)
        {
            var diff = await RunAsync(repository, ["show", "--format=", .. Diff, commit[0]], cancellationToken) ?? string.Empty;
            commits.Add(new GitCommit(commit[0][..10], DateTimeOffset.Parse(commit[1], CultureInfo.InvariantCulture).UtcDateTime, commit[2], Parse(diff)));
        }

        return commits;
    }

    private static GitFile NewFile(string repository, string path)
    {
        try
        {
            var file = new FileInfo(Path.Combine(repository, path.Replace('/', '\\')));
            if (file.Length > 1_000_000)
            {
                return new GitFile(path, "added", 0, 0, false, true, []);
            }

            var bytes = File.ReadAllBytes(file.FullName);
            if (Files.TextFileCodec.LooksBinary(bytes))
            {
                return new GitFile(path, "added", 0, 0, true, false, []);
            }

            var lines = Files.TextFileCodec.Decode(bytes).Text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
            return new GitFile(path, "added", lines.Length, 0, false, lines.Length > MaxLines, lines.Take(MaxLines).Select(x => new GitLine("+", x)).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new GitFile(path, "added", 0, 0, false, true, []);
        }
    }

    /// <summary>Reads a unified diff of one or more files.</summary>
    internal static IReadOnlyList<GitFile> Parse(string diff)
    {
        var files = new List<GitFile>();
        string? path = null;
        var change = "changed";
        int added = 0, removed = 0;
        bool binary = false, cut = false, body = false;
        var lines = new List<GitLine>();
        void Close()
        {
            if (path is not null)
            {
                files.Add(new GitFile(path, change, added, removed, binary, cut, lines));
            }

            (path, change, added, removed, binary, cut, body) = (null, "changed", 0, 0, false, false, false);
            lines = [];
        }

        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Close();
                path = Names().Match(line) is { Success: true } match ? match.Groups[1].Value : line["diff --git ".Length..];
            }
            else if (path is null)
            {
                continue;
            }
            else if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                body = true;
                Add("@", line);
            }
            else if (!body)
            {
                if (line.StartsWith("new file", StringComparison.Ordinal))
                {
                    change = "added";
                }
                else if (line.StartsWith("deleted file", StringComparison.Ordinal))
                {
                    change = "deleted";
                }
                else if (line.StartsWith("rename to ", StringComparison.Ordinal))
                {
                    (change, path) = ("renamed", line["rename to ".Length..]);
                }
                else if (line.StartsWith("+++ b/", StringComparison.Ordinal))
                {
                    path = line["+++ b/".Length..].TrimEnd('\t');
                }
                else if (line.StartsWith("Binary files", StringComparison.Ordinal))
                {
                    binary = true;
                }
            }
            else if (line.Length > 0 && line[0] is '+' or '-' or ' ')
            {
                added += line[0] == '+' ? 1 : 0;
                removed += line[0] == '-' ? 1 : 0;
                Add(line[..1], line[1..].TrimStart('\uFEFF'));
            }
        }

        Close();
        return files;

        void Add(string kind, string text)
        {
            if (lines.Count < MaxLines)
            {
                lines.Add(new GitLine(kind, text));
            }
            else
            {
                cut = true;
            }
        }
    }

    /// <summary>Null when git refuses: no repository, no commit yet.</summary>
    private async Task<string?> RunAsync(string repository, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var output = await CliProcess.RunAsync(Program!, Quiet.Concat(arguments), null, repository, null, cancellationToken);
        return output.ExitCode == 0 ? output.Text : null;
    }

    // Full folders of PATH only: a git.exe lying in a repository must never be the one that runs.
    private static string? Find()
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Append(OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd") : "/usr/bin")
            .Select(x => Path.Combine(x, name))
            .FirstOrDefault(File.Exists);
    }

    [GeneratedRegex(@"^diff --git a/.+ b/(.+)$")]
    private static partial Regex Names();
}
