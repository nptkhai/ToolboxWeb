using System.Collections.Concurrent;
using System.Text.Json;
using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Infrastructure.Ai.Cli;

/// <summary>
/// Codex on this computer (`codex exec`), with the person's own ChatGPT sign-in. Its tools are all
/// turned off, and a request in which it still reaches for one is stopped: on Windows its sandbox
/// cannot keep reading to one folder. Codex always adds the AGENTS.md of the person's .codex
/// folder; the preview says so (Ai.Adds.codex-cli). Checked with codex-cli 0.180.
/// </summary>
public sealed class CodexCliConnector(IAiCliPrograms programs) : IAiConnector
{
    // Everything that lets the model act or look around. Names this version does not know are left out.
    private static readonly string[] ToolFeatures =
    [
        "shell_tool", "unified_exec", "code_mode_host", "view_image", "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "browser_use",
        "browser_use_external", "in_app_browser", "browser_annotation_api", "computer_use", "image_generation", "goals", "sleep_tool", "tool_suggest",
        "memories", "workspace_dependencies", "skill_mcp_dependency_install", "shell_snapshot", "daemon_auto_start", "daemon_updates"
    ];

    private static readonly string[] Settings =
    [
        "approval_policy=\"never\"", "web_search=\"disabled\"", "project_doc_max_bytes=0", "include_permissions_instructions=false",
        "include_environment_context=false", "include_apps_instructions=false", "skills.include_instructions=false"
    ];

    private static readonly HashSet<string> HarmlessItems = new(StringComparer.Ordinal) { "agent_message", "reasoning", "error", "todo_list" };

    private readonly ConcurrentDictionary<AiCliProgram, IReadOnlyList<string>> _features = new();

    public async Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
    {
        var program = await FindAsync(cancellationToken);
        var features = await FeaturesAsync(program, cancellationToken);
        using var folder = new CliFolder();
        var instructions = folder.Write("instructions.md", prompt.System);
        List<string> arguments =
        [
            "exec", "--json", "--ephemeral", "--skip-git-repo-check", "--ignore-user-config", "--ignore-rules",
            "--sandbox", "read-only", "--color", "never", "-C", folder.Work, "-m", target.Model
        ];
        foreach (var feature in features)
        {
            arguments.AddRange(["--disable", feature]);
        }

        foreach (var setting in Settings)
        {
            arguments.AddRange(["-c", setting]);
        }

        arguments.AddRange(["-c", "model_instructions_file=" + JsonSerializer.Serialize(instructions.Replace('\\', '/'))]);
        if (target.Effort is { } effort)
        {
            arguments.AddRange(["-c", $"model_reasoning_effort=\"{effort}\""]);
        }

        if (prompt.Schema is { } schema)
        {
            arguments.AddRange(["--output-schema", folder.Write("schema.json", schema.ToJsonString())]);
        }

        arguments.Add("-");
        var events = new Events();
        var output = await CliProcess.RunAsync(program.Path, arguments, prompt.Content, folder.Work, events.Read, cancellationToken);
        return events.Reply(target.Model, output);
    }

    public async Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        var program = await FindAsync(cancellationToken);
        if (!await AiCliPrograms.IsSignedInAsync(AiConnectionKinds.CodexCli, program.Path, cancellationToken))
        {
            throw new AiException(AiErrorKind.CliSignedOut);
        }

        await FeaturesAsync(program, cancellationToken);
        var output = await CliProcess.RunAsync(program.Path, ["debug", "models"], null, Path.GetTempPath(), null, cancellationToken);
        return output.ExitCode == 0 ? ReadModels(output.Text) : [];
    }

    /// <summary>The models Codex itself offers. A debug command: when its form changes there is no list, and a typed name still works.</summary>
    internal static IReadOnlyList<AiModelInfo> ReadModels(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("models").EnumerateArray()
                .Where(x => Text(x, "visibility") == "list")
                .Select(x => (Id: Text(x, "slug"), Name: Text(x, "display_name")))
                .Where(x => x.Id is { Length: > 0 })
                .Select(x => new AiModelInfo(x.Id!, x.Name ?? x.Id!))
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return [];
        }
    }

    private async Task<AiCliProgram> FindAsync(CancellationToken cancellationToken) =>
        await programs.FindAsync(AiConnectionKinds.CodexCli, cancellationToken) ?? throw new AiException(AiErrorKind.CliMissing);

    private async Task<IReadOnlyList<string>> FeaturesAsync(AiCliProgram program, CancellationToken cancellationToken)
    {
        if (_features.TryGetValue(program, out var known))
        {
            return known;
        }

        var output = await CliProcess.RunAsync(program.Path, ["features", "list"], null, Path.GetTempPath(), null, cancellationToken);
        var names = output.Text.Split('\n')
            .Select(x => x.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(x => x.Length > 1 && x[1] != "removed")
            .Select(x => x[0])
            .ToHashSet(StringComparer.Ordinal);
        var features = ToolFeatures.Where(names.Contains).ToList();
        // Without this switch the model could run commands: better no answer than that.
        if (output.ExitCode != 0 || !features.Contains("shell_tool"))
        {
            throw new AiException(AiErrorKind.CliTooOld);
        }

        return _features[program] = features;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Reads the lines of `codex exec --json`.</summary>
    internal sealed class Events
    {
        private string? _answer;
        private string? _failure;
        private long _input;
        private long _output;
        private bool _completed;
        private bool _toolUsed;

        /// <summary>False once the model reaches for a tool: the caller stops the program.</summary>
        public bool Read(string line)
        {
            if (!line.StartsWith('{'))
            {
                return true;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                switch (Text(root, "type"))
                {
                    case "item.started" or "item.updated" or "item.completed" when root.TryGetProperty("item", out var item):
                        if (!HarmlessItems.Contains(Text(item, "type") ?? string.Empty))
                        {
                            _toolUsed = true;
                            return false;
                        }

                        // The last message is the answer; earlier ones are remarks on the way.
                        _answer = Text(item, "type") == "agent_message" ? Text(item, "text") : _answer;
                        break;
                    case "turn.completed":
                        _completed = true;
                        if (root.TryGetProperty("usage", out var usage))
                        {
                            _input = Number(usage, "input_tokens");
                            _output = Number(usage, "output_tokens");
                        }

                        break;
                    case "turn.failed" when root.TryGetProperty("error", out var error):
                        _failure = Text(error, "message") ?? string.Empty;
                        break;
                    case "error":
                        _failure ??= Text(root, "message") ?? string.Empty;
                        break;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                // Not one of its events.
            }

            return true;
        }

        public AiReply Reply(string model, CliOutput output)
        {
            if (_toolUsed)
            {
                throw new AiException(AiErrorKind.CliToolUse);
            }

            if (_completed && output.ExitCode == 0)
            {
                return string.IsNullOrWhiteSpace(_answer) ? throw new AiException(AiErrorKind.BadReply) : new AiReply(_answer, model, _input, _output);
            }

            throw _failure is null ? CliErrors.FromExit(output) : CliErrors.FromMessage(_failure, null);
        }

        private static long Number(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
    }
}
