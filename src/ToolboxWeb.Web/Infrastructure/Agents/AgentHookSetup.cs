using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>Whether Claude Code reports to this copy of Toolkit.</summary>
/// <param name="State">"on", "off", "old" (an entry of another version of Toolkit) or "broken" (the settings are no plain JSON, so nothing is written).</param>
/// <param name="Version">The settings file as it was read; sent back with a change.</param>
/// <param name="Snippet">What is added to it.</param>
/// <param name="AllOff">The person turned every hook off (disableAllHooks).</param>
public sealed record AgentHookStatus(string State, string SettingsPath, string Version, string Snippet, bool AllOff, bool HasSender);

/// <summary>
/// Connects Claude Code to this desktop copy (docs/AI_WORK_PLAN.md, stage 2). Its settings get one
/// entry per event that starts Windows' own curl.exe in the background: the agent never waits for
/// Toolkit, and with Toolkit closed curl ends in silence, while an "http" hook would show an error
/// in every session. Where curl sends to, and the token, stand in a file of Toolkit's data folder,
/// written again at each start: the port may differ, the person's settings stay as they are.
/// </summary>
public sealed partial class AgentHookSetup(AppModeInfo mode, IConfiguration configuration, ILogger<AgentHookSetup> logger)
{
    public const string Path = "/api/agent-hook";
    public const string TokenHeader = "X-Toolkit-Token";
    private const string SenderFile = "agent-hook.curl";

    /// <summary>
    /// The events and which tools they are asked for (all without a matcher). A tool that may take
    /// long reports its start too. ExitPlanMode is left out: naming it changes how /plan works.
    /// </summary>
    internal static readonly IReadOnlyList<(string Event, string? Matcher)> Events =
    [
        ("UserPromptSubmit", null), ("PreToolUse", "Bash|PowerShell|Agent|Task|AskUserQuestion"), ("PostToolUse", null), ("PostToolUseFailure", null),
        ("PermissionRequest", null), ("Stop", null), ("StopFailure", null), ("Interrupt", null), ("SessionEnd", null)
    ];

    private readonly object _lock = new();
    private string? _token;
    private string _address = string.Empty;

    /// <summary>Where this copy listens, on this computer only.</summary>
    public string Address => _address;

    private string SenderPath => System.IO.Path.Combine(mode.DataRoot, SenderFile);

    private static string Curl => System.IO.Path.Combine(Environment.SystemDirectory, "curl.exe");

    /// <summary>The person's settings of Claude Code. Desktop:ClaudeFolder is for trying things out.</summary>
    private string SettingsPath => System.IO.Path.Combine(
        configuration["Desktop:ClaudeFolder"] is { Length: > 0 } folder ? folder
            : Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } own ? own
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"),
        "settings.json");

    /// <summary>Called once Toolkit listens. A file of an earlier start gets the address of this one and keeps its token.</summary>
    public void ListenAt(string address)
    {
        lock (_lock)
        {
            _address = address.TrimEnd('/');
            try
            {
                if (File.Exists(SenderPath) && TokenLine().Match(File.ReadAllText(SenderPath)) is { Success: true } match)
                {
                    _token = match.Groups[1].Value;
                    WriteSender();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The address for Claude Code's hooks could not be written.");
            }
        }
    }

    /// <summary>The token a request must carry; null while nothing was connected.</summary>
    public bool IsMine(string? token)
    {
        var mine = _token;
        return mine is not null && token is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(mine), Encoding.UTF8.GetBytes(token));
    }

    public AgentHookStatus Read()
    {
        var (text, version) = ReadSettings();
        var snippet = new JsonObject { ["hooks"] = Mine() }.ToJsonString(Format("\n", 2, ' '));
        var hasSender = OperatingSystem.IsWindows() && File.Exists(Curl);
        try
        {
            var root = Parse(text);
            var wanted = Mine();
            var hooks = root["hooks"] as JsonObject;
            var found = hooks is null ? 0 : hooks.Sum(x => Groups(x.Value).Count(HasMine));
            var same = hooks is not null && found == Events.Count && Events.All(x => Groups(hooks[x.Event]).Any(y => JsonNode.DeepEquals(y, wanted[x.Event]![0])));
            // Entries without the file they point to send nothing.
            var state = found == 0 ? "off" : same && _token is not null ? "on" : "old";
            return new AgentHookStatus(state, SettingsPath, version, snippet, root["disableAllHooks"] is JsonValue off && off.TryGetValue<bool>(out var all) && all, hasSender);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new AgentHookStatus("broken", SettingsPath, version, snippet, false, hasSender);
        }
    }

    /// <summary>Adds the entries, or takes them away; everything else in the settings stays. The old file is copied first.</summary>
    /// <returns>False when the settings are another file than the person was shown, or cannot be changed safely.</returns>
    public bool Change(bool connect, string? shown)
    {
        lock (_lock)
        {
            var (text, version) = ReadSettings();
            if (version != shown)
            {
                return false;
            }

            JsonObject before;
            try
            {
                before = Parse(text);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return false;
            }

            var after = Without(before);
            if (connect)
            {
                if (after["hooks"] is not (null or JsonObject))
                {
                    return false;
                }

                var hooks = after["hooks"] as JsonObject ?? [];
                after["hooks"] ??= hooks;
                foreach (var (name, groups) in Mine().ToList())
                {
                    if (hooks[name] is null)
                    {
                        hooks[name] = groups!.DeepClone();
                    }
                    else if (hooks[name] is JsonArray list)
                    {
                        list.Add(groups![0]!.DeepClone());
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            var indent = Indent().Match(text);
            var written = after.ToJsonString(Format(text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n", indent.Success ? indent.Groups[1].Length : 2, indent.Success ? indent.Groups[1].Value[0] : ' '))
                + (text.Length == 0 || text.EndsWith('\n') ? "\n" : string.Empty);
            // What is not ours must be the same as before; else the file has something this does not understand.
            if (!JsonNode.DeepEquals(Without(Parse(written)), Without(before)))
            {
                return false;
            }

            if (connect)
            {
                _token ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                WriteSender();
            }

            WriteSettings(written, text.Length > 0);
            if (!connect)
            {
                _token = null;
                File.Delete(SenderPath);
            }

            return true;
        }
    }

    // ------------------------------------------------------------------ the entries

    private JsonObject Mine()
    {
        var hooks = new JsonObject();
        foreach (var (name, matcher) in Events)
        {
            var group = new JsonObject();
            if (matcher is not null)
            {
                group["matcher"] = matcher;
            }

            // "-q" first: the person's own .curlrc may name a proxy or print things.
            group["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = Curl, ["args"] = new JsonArray("-q", "-K", SenderPath), ["async"] = true, ["timeout"] = 5 });
            hooks[name] = new JsonArray(group);
        }

        return hooks;
    }

    private static IEnumerable<JsonNode> Groups(JsonNode? groups) => groups is JsonArray list ? list.OfType<JsonNode>() : [];

    private bool HasMine(JsonNode group) => group is JsonObject x && Groups(x["hooks"]).Any(IsMine);

    // Also the leftover of a copy whose data folder is gone: it sends nothing any more.
    private bool IsMine(JsonNode handler) =>
        handler is JsonObject x && x["args"] is JsonArray args && args.Any(y => y is JsonValue value && value.TryGetValue<string>(out var text)
            && (text.Equals(SenderPath, StringComparison.OrdinalIgnoreCase) || (text.EndsWith("\\" + SenderFile, StringComparison.OrdinalIgnoreCase) && !File.Exists(text))));

    /// <summary>The settings without the entries of this copy, and without what only held them.</summary>
    private JsonObject Without(JsonObject settings)
    {
        var copy = (JsonObject)settings.DeepClone();
        if (copy["hooks"] is not JsonObject hooks)
        {
            return copy;
        }

        foreach (var (name, value) in hooks.ToList())
        {
            if (value is not JsonArray groups || !groups.OfType<JsonNode>().Any(HasMine))
            {
                continue;
            }

            foreach (var group in groups.OfType<JsonNode>().Where(HasMine).ToList())
            {
                var handlers = (JsonArray)group["hooks"]!;
                foreach (var handler in handlers.OfType<JsonNode>().Where(IsMine).ToList())
                {
                    handlers.Remove(handler);
                }

                if (handlers.Count == 0)
                {
                    groups.Remove(group);
                }
            }

            if (groups.Count == 0)
            {
                hooks.Remove(name);
            }
        }

        if (hooks.Count == 0)
        {
            copy.Remove("hooks");
        }

        return copy;
    }

    // ------------------------------------------------------------------ files

    private void WriteSender()
    {
        Directory.CreateDirectory(mode.DataRoot);
        File.WriteAllText(SenderPath, $"""
            # Written by Toolkit at each start. Claude Code's hooks use it to tell Toolkit what an AI session does.
            url = "{_address}{Path}"
            request = "POST"
            header = "Content-Type: application/json"
            header = "{TokenHeader}: {_token}"
            data-binary = "@-"
            output = "NUL"
            noproxy = "*"
            connect-timeout = 1
            max-time = 3
            silent
            """.ReplaceLineEndings("\n") + "\n");
    }

    private (string Text, string Version) ReadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            return (string.Empty, "none");
        }

        var bytes = File.ReadAllBytes(SettingsPath);
        return (TextFileCodec.Decode(bytes).Text, TextFileCodec.Hash(bytes));
    }

    private void WriteSettings(string text, bool exists)
    {
        // A link leads to where the person really keeps the file.
        var target = (exists ? File.ResolveLinkTarget(SettingsPath, returnFinalTarget: true)?.FullName : null) ?? SettingsPath;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        if (exists)
        {
            var store = Directory.CreateDirectory(System.IO.Path.Combine(mode.DataRoot, DossierStore.BackupFolder, "claude")).FullName;
            File.Copy(target, System.IO.Path.Combine(store, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}_settings.json"), overwrite: true);
        }

        // Claude Code watches this file: it must never see half of it.
        var temp = target + ".toolkit";
        File.WriteAllText(temp, text);
        File.Move(temp, target, overwrite: true);
    }

    private static JsonObject Parse(string text) =>
        text.Trim().Length == 0 ? [] : JsonNode.Parse(text) as JsonObject ?? throw new JsonException("The settings are not an object.");

    private static JsonSerializerOptions Format(string newLine, int indent, char character) =>
        new() { WriteIndented = true, NewLine = newLine, IndentSize = Math.Clamp(indent, 0, 8), IndentCharacter = character == '\t' ? '\t' : ' ', Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex(@"^header = ""X-Toolkit-Token: ([0-9a-f]{64})""", RegexOptions.Multiline)]
    private static partial Regex TokenLine();

    [GeneratedRegex(@"\n([ \t]+)""")]
    private static partial Regex Indent();
}
