using System.Text.Json;
using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Infrastructure.Ai.Cli;

/// <summary>
/// Claude Code on this computer (`claude -p`), with the person's own sign-in: no tools, no MCP
/// servers, none of the person's settings, notes or plugins, and no session kept. Not --bare: that
/// mode takes an API key only and ignores the sign-in.
/// </summary>
public sealed class ClaudeCliConnector(IAiCliPrograms programs) : IAiConnector
{
    // Claude Code cannot list models. These names always mean the newest of their family.
    private static readonly string[] Families = ["opus", "sonnet", "haiku"];

    public async Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
    {
        var program = await FindAsync(cancellationToken);
        using var folder = new CliFolder();
        List<string> arguments =
        [
            "-p", "--output-format", "json", "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--safe-mode",
            "--no-session-persistence", "--disable-slash-commands", "--no-chrome", "--permission-mode", "dontAsk",
            "--model", target.Model, "--system-prompt", prompt.System
        ];
        if (target.Effort is { } effort)
        {
            arguments.AddRange(["--effort", effort]);
        }

        if (prompt.Schema is { } schema)
        {
            arguments.AddRange(["--json-schema", schema.ToJsonString()]);
        }

        var output = await CliProcess.RunAsync(program.Path, arguments, prompt.Content, folder.Work, null, cancellationToken);
        return Read(output, target.Model, prompt.Schema is not null);
    }

    public async Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        var program = await FindAsync(cancellationToken);
        if (!await AiCliPrograms.IsSignedInAsync(AiConnectionKinds.ClaudeCli, program.Path, cancellationToken))
        {
            throw new AiException(AiErrorKind.CliSignedOut);
        }

        // A full model name works too, but only a request can tell whether it exists.
        return Families.Append(target.Model).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Select(x => new AiModelInfo(x, x)).ToList();
    }

    internal static AiReply Read(CliOutput output, string model, bool structured)
    {
        try
        {
            using var document = JsonDocument.Parse(output.Text);
            var root = document.RootElement;
            var text = root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String ? result.GetString() : null;
            if (output.ExitCode != 0 || (root.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True))
            {
                throw CliErrors.FromMessage(text ?? string.Empty, root.TryGetProperty("api_error_status", out var status) && status.ValueKind == JsonValueKind.Number ? status.GetInt32() : null);
            }

            if (structured && root.TryGetProperty("structured_output", out var answer) && answer.ValueKind == JsonValueKind.Object)
            {
                text = answer.GetRawText();
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                throw new AiException(AiErrorKind.BadReply);
            }

            root.TryGetProperty("usage", out var usage);
            return new AiReply(text, model,
                Number(usage, "input_tokens") + Number(usage, "cache_creation_input_tokens") + Number(usage, "cache_read_input_tokens"),
                Number(usage, "output_tokens"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw output.ExitCode == 0 ? new AiException(AiErrorKind.BadReply) : CliErrors.FromExit(output);
        }
    }

    private async Task<AiCliProgram> FindAsync(CancellationToken cancellationToken) =>
        await programs.FindAsync(AiConnectionKinds.ClaudeCli, cancellationToken) ?? throw new AiException(AiErrorKind.CliMissing);

    private static long Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
}
