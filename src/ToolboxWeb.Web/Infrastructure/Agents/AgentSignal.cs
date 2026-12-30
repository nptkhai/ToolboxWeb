using System.Text.Json;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>What a session is doing.</summary>
public static class AgentStates
{
    public const string Running = "running";

    /// <summary>It asked the person a question.</summary>
    public const string Asking = "asking";

    /// <summary>It waits for a permission.</summary>
    public const string Permission = "permission";

    /// <summary>It answered; a command it started still runs and will wake it.</summary>
    public const string Background = "background";

    /// <summary>It answered and waits for the next request.</summary>
    public const string Idle = "idle";

    /// <summary>The service refused or failed: limits, sign-in, a server error.</summary>
    public const string Failed = "failed";

    /// <summary>The person stopped it.</summary>
    public const string Stopped = "stopped";

    public const string Ended = "ended";
}

public static class AgentKinds
{
    public const string Prompt = "prompt";
    public const string Read = "read";
    public const string Search = "search";
    public const string Edit = "edit";
    public const string Run = "run";
    public const string Ask = "ask";
    public const string Permission = "permission";
    public const string Web = "web";
    public const string Agent = "agent";
    public const string Tool = "tool";
    public const string Stop = "stop";
    public const string Failed = "failed";
    public const string Interrupt = "interrupt";
    public const string End = "end";
}

/// <summary>A short command of the workflow, or an issue that was only mentioned (then without steps).</summary>
public sealed record AgentCommand(string Key, string? Steps, bool IsCommand);

/// <summary>What one hook call says, without anything that is not kept.</summary>
/// <param name="Phase">"start" and "end" of a tool call, "once" for all else.</param>
/// <param name="Text">A file, a command (masked) or the kind of an error.</param>
/// <param name="Said">What the agent asks the person. Only for the screen, never stored.</param>
/// <param name="FolderKey">The issue whose folder a tool wrote into.</param>
/// <param name="IsInside">The session or the file is in the work folder.</param>
public sealed record AgentSignal(
    string SessionId, string Folder, bool IsInside, string Kind, string Phase, string State, string Text,
    string? Reason = null, bool? Ok = null, int? DurationMs = null, string? ToolUseId = null, string? Said = null, AgentCommand? Command = null, string? FolderKey = null);

/// <summary>
/// Reads what Claude Code's hooks send (https://code.claude.com/docs/en/hooks). Pure. Here is decided
/// what may be kept: which tool, which file, the masked command, how long and whether it worked.
/// What the person typed, contents of files and outputs of commands are left behind.
/// </summary>
public static partial class AgentSignalReader
{
    internal const int MaxText = 300;

    /// <param name="root">The work folder.</param>
    /// <param name="isKnown">Whether an issue of this key has a folder there.</param>
    /// <returns>Null for what does not matter here.</returns>
    public static AgentSignal? Read(JsonElement body, string root, Func<string, bool> isKnown)
    {
        if (Text(body, "session_id") is not { Length: > 0 and <= 80 } session || Text(body, "hook_event_name") is not { } name)
        {
            return null;
        }

        var cwd = Text(body, "cwd") ?? string.Empty;
        var tool = Text(body, "tool_name") ?? string.Empty;
        var input = body.TryGetProperty("tool_input", out var given) && given.ValueKind == JsonValueKind.Object ? given : default;
        var path = Text(input, "file_path") ?? Text(input, "notebook_path") ?? Text(input, "path");
        var signal = new AgentSignal(session, Place(cwd, root), IsInside(cwd, root) || (path is not null && IsInside(path, root)), string.Empty, "once", AgentStates.Running, string.Empty);
        switch (name)
        {
            case "UserPromptSubmit":
                var prompt = (Text(body, "prompt") ?? string.Empty).Normalize();
                // A finished background task or another program speaks here too, in tags.
                return prompt.TrimStart().StartsWith('<')
                    ? signal
                    : CommandOf(prompt, isKnown) is { } command
                        ? signal with { Kind = AgentKinds.Prompt, Command = command, Text = command.Steps ?? string.Empty }
                        : signal with { Kind = AgentKinds.Prompt };
            case "PreToolUse":
                return Tool(signal, tool, input, root) with { Phase = "start", ToolUseId = Id(body) };
            case "PostToolUse":
                return Tool(signal, tool, input, root) with { Phase = "end", State = AgentStates.Running, Said = null, ToolUseId = Id(body), Ok = true, DurationMs = Number(body, "duration_ms") };
            case "PostToolUseFailure":
                var failed = Tool(signal, tool, input, root);
                return failed with { Phase = "end", State = AgentStates.Running, Said = null, FolderKey = null, ToolUseId = Id(body), Ok = false, DurationMs = Number(body, "duration_ms"), Reason = ExitCode().Match(Text(body, "error") ?? string.Empty) is { Success: true } code ? code.Groups[1].Value : null };
            case "PermissionRequest":
                var wanted = Tool(signal, tool, input, root);
                // The question itself was told by its own start.
                return wanted.Kind == AgentKinds.Ask ? wanted with { Kind = string.Empty } : signal with { Kind = AgentKinds.Permission, State = AgentStates.Permission, Reason = Cut(tool, 80), Text = wanted.Text, Said = wanted.Text };
            case "Stop":
                var waits = body.TryGetProperty("background_tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array && tasks.GetArrayLength() > 0;
                return signal with { Kind = AgentKinds.Stop, State = waits ? AgentStates.Background : AgentStates.Idle };
            case "StopFailure":
                return signal with { Kind = AgentKinds.Failed, State = AgentStates.Failed, Reason = Cut(Text(body, "error") ?? "unknown", 80), Text = Cut(Text(body, "error") ?? "unknown", 80) };
            case "Interrupt":
                return signal with { Kind = AgentKinds.Interrupt, State = AgentStates.Stopped };
            case "SessionEnd":
                return signal with { Kind = AgentKinds.End, State = AgentStates.Ended };
            default:
                return null;
        }
    }

    /// <summary>One tool call in a few words, for the list of what was refused.</summary>
    public static string Describe(JsonElement body, string root)
    {
        var input = body.TryGetProperty("tool_input", out var given) && given.ValueKind == JsonValueKind.Object ? given : default;
        var name = Text(body, "tool_name") ?? string.Empty;
        var text = Text(input, "command") is { } command ? Masked(command) : Place(Text(input, "file_path") ?? Text(input, "notebook_path"), root);
        return text.Length > 0 ? $"{name}: {text}" : name;
    }

    /// <summary>"edu,web ABC-101 Bước 1,2,3" and the other forms of the workflow's AGENTS.md; else the one known issue the text names.</summary>
    internal static AgentCommand? CommandOf(string prompt, Func<string, bool> isKnown)
    {
        var line = prompt.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? string.Empty;
        if (PromptCommand().Match(line) is { Success: true } order)
        {
            var asked = order.Groups["step"].Value.ToLowerInvariant();
            return new AgentCommand(order.Groups["key"].Value.ToUpperInvariant(), order.Groups["approve"].Success ? $"{asked} approve" : order.Groups["ask"].Success ? $"{asked} {AgentWorkflow.AskWord}" : asked, true);
        }

        if (ShortCommand().Match(line) is { Success: true } match)
        {
            var steps = match.Groups["steps"].Success ? Spaces().Replace(match.Groups["steps"].Value, string.Empty) : "1,2,3";
            var mark = match.Groups["mark"].Value.ToLowerInvariant();
            return new AgentCommand(match.Groups["key"].Value.ToUpperInvariant(), mark.Length == 0 ? steps : $"{steps} {mark}", true);
        }

        var named = IssueKey().Matches(prompt).Select(x => x.Value).Distinct(StringComparer.Ordinal).Where(isKnown).Take(2).ToList();
        return named.Count == 1 ? new AgentCommand(named[0], null, false) : null;
    }

    private static AgentSignal Tool(AgentSignal signal, string tool, JsonElement input, string root)
    {
        var path = Text(input, "file_path") ?? Text(input, "notebook_path") ?? Text(input, "path");
        switch (tool)
        {
            case "Read":
                return signal with { Kind = AgentKinds.Read, Text = Place(path, root) };
            case "Glob" or "Grep":
                return signal with { Kind = AgentKinds.Search, Text = Masked($"{Text(input, "pattern")} {(path is null ? string.Empty : Place(path, root))}") };
            case "Write" or "Edit" or "MultiEdit" or "NotebookEdit":
                return signal with { Kind = AgentKinds.Edit, Text = Place(path, root), FolderKey = FolderKeyOf(path, root) };
            case "Bash" or "PowerShell":
                return signal with { Kind = AgentKinds.Run, Text = Masked(Text(input, "command")) };
            case "AskUserQuestion":
                return signal with { Kind = AgentKinds.Ask, State = AgentStates.Asking, Said = Questions(input) };
            case "WebFetch":
                return signal with { Kind = AgentKinds.Web, Text = Uri.TryCreate(Text(input, "url"), UriKind.Absolute, out var url) ? Cut(url.Host, MaxText) : string.Empty };
            case "WebSearch":
                return signal with { Kind = AgentKinds.Web };
            case "Agent" or "Task":
                return signal with { Kind = AgentKinds.Agent, Text = Cut(Text(input, "subagent_type") ?? string.Empty, 80) };
            default:
                // "mcp__server__tool" reads better as "server: tool".
                var parts = tool.Split("__", StringSplitOptions.RemoveEmptyEntries);
                return signal with { Kind = AgentKinds.Tool, Text = Cut(parts is ["mcp", var server, .. var rest] ? $"{server}: {string.Join(' ', rest)}" : tool, 120) };
        }
    }

    private static string? Questions(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty("questions", out var list) && list.ValueKind == JsonValueKind.Array
            ? Cut(string.Join('\n', list.EnumerateArray().Select(x => Text(x, "question")).Where(x => !string.IsNullOrWhiteSpace(x))), 1000)
            : null;

    /// <summary>TASK\issues\PROJECT\KEY\… and the older TASK\KEY\….</summary>
    private static string? FolderKeyOf(string? path, string root)
    {
        var parts = Place(path, root).Split('\\', '/');
        return parts.Length < 3 || !parts[0].Equals(AgentWorkspace.TaskFolder, StringComparison.OrdinalIgnoreCase) ? null
            : DossierReader.IsKey(parts[1]) ? parts[1]
            : parts.Length > 4 && parts[1].Equals("issues", StringComparison.OrdinalIgnoreCase) && DossierReader.IsKey(parts[3]) ? parts[3]
            : null;
    }

    private static bool IsInside(string path, string root)
    {
        try
        {
            return Path.IsPathFullyQualified(path) && FilePathGuard.IsInside(root, Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>A path as the screen shows it: from the work folder on, or with ~ for the person's own folder.</summary>
    internal static string Place(string? path, string root)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        if (IsInside(path, root))
        {
            var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
            return Cut(relative == "." ? string.Empty : relative, MaxText);
        }

        if (IsInside(path, root + GitWorktrees.Suffix))
        {
            // The issue's own copy reads like the repository: "edu\Forms\A.cs" without the issue before it.
            var parts = Path.GetRelativePath(root + GitWorktrees.Suffix, Path.GetFullPath(path)).Split(Path.DirectorySeparatorChar, 2);
            return Cut(parts.Length > 1 ? parts[1] : string.Empty, MaxText);
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Cut(home.Length > 0 && path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path, MaxText);
    }

    // Masked before it is cut: half a password is still one.
    private static string Masked(string? text) => Cut(AiRedactor.Redact(Spaces().Replace((text ?? string.Empty)[..Math.Min(text?.Length ?? 0, 4000)], " ").Trim()).Text, MaxText);

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    private static string? Id(JsonElement body) => Text(body, "tool_use_id") is { Length: > 0 and <= 80 } id ? id : null;

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number is >= 0 and < int.MaxValue ? (int)number : null;

    // The issue alone, or with its steps; a step may be followed by questions of the person.
    [GeneratedRegex(@"^(?:[\w.\-]+(?:\s*,\s*[\w.\-]+)*\s+)?(?<key>[A-Z][A-Z0-9]*-\d+)(?:\s*\z|\s+(?:Bước|Buoc|Step)\s*(?<steps>[0-5](?:\s*,\s*[0-5])*)(?:\s+(?<mark>confirm|approve))?(?![\w,]))", RegexOptions.IgnoreCase)]
    private static partial Regex ShortCommand();

    // "Làm theo TASK\prompts-6-buoc: ABC-101, repo edu,web, bước 2" (README.md of that folder).
    [GeneratedRegex(@"^Làm theo\s+[""'`]?TASK[\\/]prompts-[36]-buoc(?:[\\/](?:README\.md)?)?[""'`]?\s*:\s*(?<key>[A-Z][A-Z0-9]*-\d+)\s*,\s*(?:repo\s+[\w.\-]+(?:\s*,\s*(?!bước\b)[\w.\-]+)*\s*,\s*)?bước\s*(?<step>[1-6][ab]?)(?:(?<approve>\s+approve)|(?<ask>\s+hỏi lại))?(?![\w,])", RegexOptions.IgnoreCase)]
    private static partial Regex PromptCommand();

    [GeneratedRegex(@"(?<![A-Za-z0-9-])[A-Z][A-Z0-9]*-\d+(?![\w-])")]
    private static partial Regex IssueKey();

    [GeneratedRegex(@"^Exit code (-?\d{1,10})")]
    private static partial Regex ExitCode();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
