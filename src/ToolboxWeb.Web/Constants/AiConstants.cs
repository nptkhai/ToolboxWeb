namespace ToolboxWeb.Web.Constants;

/// <summary>The kinds of AI service Toolkit can talk to (Infrastructure/Ai).</summary>
public static class AiConnectionKinds
{
    public const string Anthropic = "anthropic";

    /// <summary>OpenAI itself, or any server with the same API at another address.</summary>
    public const string OpenAi = "openai";

    /// <summary>Codex on this computer, with the person's own sign-in (Infrastructure/Ai/Cli). Desktop only.</summary>
    public const string CodexCli = "codex-cli";

    /// <summary>Claude Code on this computer, likewise.</summary>
    public const string ClaudeCli = "claude-cli";

    public static readonly IReadOnlyList<string> Cli = [CodexCli, ClaudeCli];

    /// <summary>Services reached with an address and a key: the only ones on the IIS site.</summary>
    public static readonly IReadOnlyList<string> Remote = [Anthropic, OpenAi];

    public static readonly IReadOnlyList<string> All = [.. Remote, .. Cli];

    /// <summary>A program on this computer instead of an address and a key.</summary>
    public static bool IsCli(string? kind) => kind is not null && Cli.Contains(kind);

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind);
}

/// <summary>How hard a model should think. Not every model takes every level; null leaves it to the model.</summary>
public static class AiEfforts
{
    public static readonly IReadOnlyList<string> All = ["low", "medium", "high", "xhigh", "max"];

    public static bool IsKnown(string? effort) => effort is not null && All.Contains(effort);
}

/// <summary>What AI is used for. A feature is added here together with its screen.</summary>
public static class AiFeatures
{
    /// <summary>The "Try it" box of the AI connections tab.</summary>
    public const string Trial = "trial";

    /// <summary>Hours for a new subtask (Requests).</summary>
    public const string Estimate = "estimate";

    /// <summary>A summary of an issue (Requests, Workflow).</summary>
    public const string Summary = "summary";

    /// <summary>The text of a work log (the log dialog).</summary>
    public const string Worklog = "worklog";

    /// <summary>The estimate asked for finished subtasks, to see how good it is; uses the connection of <see cref="Estimate"/>.</summary>
    public const string EstimateTrial = "estimate-trial";

    /// <summary>Questions about Jira (the Jira assistant).</summary>
    public const string Assistant = "assistant";

    /// <summary>The ones a connection can be picked for.</summary>
    public static readonly IReadOnlyList<string> Selectable = [Estimate, Summary, Worklog, Assistant];
}
