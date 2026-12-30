using System.Text.Json;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>Where a run started by Toolkit may write.</summary>
/// <param name="Root">The work folder.</param>
/// <param name="IssueFolder">The issue's own folder; it may not exist before Step 1.</param>
/// <param name="Files">Full paths of the approved Scope Lock; empty for every step but the approval.</param>
/// <param name="Temp">Folders for passing work, the agent's own scratch folder among them.</param>
/// <param name="Copies">Repository → the issue's own copy of it, where its source is worked on.</param>
/// <param name="Writer">The role that writes the files of the Scope Lock; null lets the main session do it.</param>
public sealed record AgentRunScope(string Root, string IssueFolder, IReadOnlySet<string> Files, IReadOnlyList<string> Temp, string? Writer = null, IReadOnlyDictionary<string, string>? Copies = null);

/// <param name="Decision">"deny" refuses, "ask" lets the person decide in Toolkit, "" leaves it to Claude Code's own rules.</param>
/// <param name="Reason">For the agent: why, and that it should not look for another way.</param>
public sealed record AgentVerdict(string Decision, string Reason)
{
    public static readonly AgentVerdict None = new(string.Empty, string.Empty);
}

/// <summary>
/// Looks at every tool call of a run before it happens (docs/AI_WORK_PLAN.md, stage 3). Pure. The
/// file tools can be held to the scope exactly. A shell command cannot: its text is searched for what
/// must never happen, and what it really changed is found afterwards by <see cref="WorkspacePicture"/>.
/// </summary>
public static partial class AgentRunGuard
{
    private static readonly HashSet<string> NoFiles = [];

    // Only looking: every other git command changes files, history or the server.
    private static readonly HashSet<string> GitReads = new(StringComparer.Ordinal)
    {
        "status", "diff", "log", "show", "blame", "grep", "ls-files", "ls-tree", "rev-parse", "rev-list", "cat-file", "describe", "shortlog", "merge-base", "name-rev", "for-each-ref", "check-ignore", "check-attr",
        "count-objects", "diff-tree", "diff-index", "diff-files", "show-ref", "version", "help", "whatchanged", "reflog"
    };

    // Harmless only with these words after them.
    private static readonly Dictionary<string, Regex> GitReadsWith = new(StringComparer.Ordinal)
    {
        ["branch"] = BranchRead(), ["stash"] = StashRead(), ["remote"] = RemoteRead(), ["config"] = ConfigRead(), ["tag"] = TagRead(), ["worktree"] = WorktreeRead(), ["submodule"] = SubmoduleRead()
    };

    public static AgentVerdict Judge(JsonElement body, AgentRunScope scope)
    {
        var tool = Text(body, "tool_name") ?? string.Empty;
        var input = body.TryGetProperty("tool_input", out var given) && given.ValueKind == JsonValueKind.Object ? given : default;
        switch (tool)
        {
            case "Write" or "Edit" or "MultiEdit" or "NotebookEdit":
                var path = Text(input, "file_path") ?? Text(input, "notebook_path") ?? string.Empty;
                if (scope.Copies?.FirstOrDefault(x => IsIn(Path.Combine(scope.Root, x.Key), path)) is { Value: { } copy })
                {
                    return Deny($"Không sửa bản chính của repo. Issue này có bản riêng ở {copy}: sửa tệp tương ứng trong đó.");
                }

                if (scope.Writer is { } writer && Text(body, "agent_type") != writer && scope.Files.Count > 0 && MayWrite(path, scope) && !MayWrite(path, scope with { Files = NoFiles }))
                {
                    return Deny($"Chỉ vai {writer} được sửa mã nguồn. Giao việc này cho sub-agent {writer}, không sửa bằng cách khác.");
                }

                return MayWrite(path, scope) ? AgentVerdict.None : Deny(scope.Files.Count > 0
                    ? "Tệp này nằm ngoài Scope Lock đã duyệt. Dừng lại, ghi nhận scope drift trong hồ sơ và báo người dùng; không sửa bằng cách khác."
                    : "Ở bước này chỉ được ghi trong thư mục hồ sơ của issue. Không sửa bằng cách khác.");
            case "Bash" or "PowerShell" or "Monitor":
                return Command(Text(input, "command") ?? string.Empty);
            default:
                // CodeGraph only reads the index; other servers may write somewhere outside this computer.
                return tool.StartsWith("mcp__", StringComparison.Ordinal) && !tool.StartsWith("mcp__codegraph__", StringComparison.OrdinalIgnoreCase)
                    ? Ask("Công cụ này kết nối ra ngoài, cần người dùng cho phép.")
                    : AgentVerdict.None;
        }
    }

    internal static bool MayWrite(string path, AgentRunScope scope)
    {
        string full;
        try
        {
            if (!Path.IsPathFullyQualified(path))
            {
                return false;
            }

            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return FilePathGuard.IsInside(scope.IssueFolder, full) || scope.Files.Contains(full) || scope.Temp.Any(x => FilePathGuard.IsInside(x, full) && !FilePathGuard.IsInside(scope.Root, full) && !FilePathGuard.IsInside(scope.Root + GitWorktrees.Suffix, full));
    }

    private static bool IsIn(string folder, string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path) && FilePathGuard.IsInside(folder, Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static AgentVerdict Command(string command)
    {
        // "git -C folder -c a=b push", 'git.exe push', "& git push": the first word that is no option.
        foreach (Match match in Git().Matches(command))
        {
            var verb = match.Groups["verb"].Value.ToLowerInvariant();
            var rest = match.Groups["rest"].Value;
            if (!GitReads.Contains(verb) && !(GitReadsWith.TryGetValue(verb, out var harmless) && harmless.IsMatch(rest)))
            {
                return Deny($"Toolkit không cho chạy git {verb}: AI chỉ được xem git. Người dùng tự commit, push và đổi nhánh. Không tìm cách khác.");
            }
        }

        return Database().IsMatch(command) ? Ask("Lệnh này kết nối cơ sở dữ liệu, cần người dùng cho phép.")
            : Sends().IsMatch(command) ? Ask("Lệnh này gửi dữ liệu lên máy chủ, cần người dùng cho phép.")
            : Removes().IsMatch(command) ? Ask("Lệnh này xóa hoặc chuyển tệp, cần người dùng cho phép.")
            : AgentVerdict.None;
    }

    private static AgentVerdict Deny(string reason) => new("deny", reason);

    private static AgentVerdict Ask(string reason) => new("ask", reason);

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex("""(?<![\w./\\-])(?:[\w:./\\ ()-]*[\\/])?git(?:\.exe)?["']?(?:\s+(?:-[Cc]\s+(?:"[^"]*"|'[^']*'|\S+)|--(?:git-dir|work-tree|namespace|exec-path)(?:\s+|=)(?:"[^"]*"|'[^']*'|\S+)|-{1,2}[\w-]+(?:=\S+)?))*\s+["']?(?<verb>[A-Za-z][\w-]*)["']?(?<rest>[^\r\n;|&]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex Git();

    [GeneratedRegex(@"^\s*(?:(?:-(?:a|r|v|vv|avv|rv)|--(?:all|remotes|list|show-current|verbose|contains|merged|no-merged|sort=\S+|format=\S+)(?:\s+[\w./*-]+)?)\s*)*$")]
    private static partial Regex BranchRead();

    [GeneratedRegex(@"^\s*(?:list|show)\b")]
    private static partial Regex StashRead();

    [GeneratedRegex(@"^\s*(?:-v\s*|show\b.*|get-url\b.*)?$")]
    private static partial Regex RemoteRead();

    // "git config user.name" alone asks; with a value behind it, it writes.
    [GeneratedRegex(@"^\s*(?:--(?:local|global|system)\s+)?(?:(?:--get(?:-all|-regexp)?|--list|-l|get|list)\b|[A-Za-z][\w-]*(?:\.[\w-]+)+\s*$)")]
    private static partial Regex ConfigRead();

    [GeneratedRegex(@"^\s*(?:(?:-l|--list|--contains|--points-at)\b.*)?$")]
    private static partial Regex TagRead();

    [GeneratedRegex(@"^\s*list\b")]
    private static partial Regex WorktreeRead();

    [GeneratedRegex(@"^\s*(?:status|summary)\b")]
    private static partial Regex SubmoduleRead();

    [GeneratedRegex(@"(?<![\w-])(?:sqlcmd|osql|bcp|mysql|psql|sqlplus|Invoke-Sqlcmd)(?:\.exe)?(?![\w-])|\b(?:SqlConnection|pyodbc|pymssql|OleDbConnection|OdbcConnection)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Database();

    [GeneratedRegex(@"(?:-X|--request)[\s=]*[""']?(?:POST|PUT|DELETE|PATCH)\b|-Method[\s:]+[""']?(?:Post|Put|Delete|Patch)\b|\brequests\.(?:post|put|delete|patch)\b|\bmethod\s*=\s*[""'](?:POST|PUT|DELETE|PATCH)\b|(?<![\w-])(?:gh|glab)(?:\.exe)?\s+(?:pr|mr|issue|release|api|repo)\b|(?<![\w-])(?:npm|dotnet\s+nuget)\s+(?:publish|push)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Sends();

    [GeneratedRegex(@"(?:^|[\s;|&({])(?:rm|rmdir|rd|del|erase|unlink|Remove-Item|Move-Item|Rename-Item|Clear-Content|shutil\.(?:rmtree|move))(?:\.exe)?(?=[\s(])|\bos\.(?:remove|unlink|rmdir|rename|replace)\s*\(|\[(?:System\.)?IO\.(?:File|Directory)\]::(?:Delete|Move)", RegexOptions.IgnoreCase)]
    private static partial Regex Removes();
}
