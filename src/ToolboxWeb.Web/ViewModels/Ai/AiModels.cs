namespace ToolboxWeb.Web.ViewModels.Ai;

/// <summary>The user's rules for using AI (Domain/AiSettings.Data).</summary>
public sealed class AiRules
{
    public const int MaxDailyLimit = 1000;
    public const int MaxParallelLimit = 5;

    /// <summary>Off until the person turns it on: nothing is sent before that.</summary>
    public bool Enabled { get; set; }

    /// <summary>Jira project keys whose issues are never sent.</summary>
    public List<string> BlockedProjects { get; set; } = [];

    public int DailyLimit { get; set; } = 100;
    public int MaxParallel { get; set; } = 2;

    /// <summary>Feature (Constants/AiFeatures.Selectable) → connection id; a feature that is missing takes the first enabled connection.</summary>
    public Dictionary<string, int> FeatureConnections { get; set; } = [];

    /// <summary>Adds pieces of source code from <see cref="SourceFolder"/> to an estimate (Infrastructure/Ai/AiSourceFinder.cs).</summary>
    public bool SourceEnabled { get; set; }
    public string? SourceFolder { get; set; }

    /// <summary>The last check of the estimates against finished work; written by the server only.</summary>
    public AiEstimateTrial? EstimateTrial { get; set; }

    /// <summary>The Jira assistant sends what it read without a click for each step; off, so it is seen first.</summary>
    public bool AssistantAuto { get; set; }

    /// <summary>What AI apps may ask Toolkit; changed by McpAccessService only.</summary>
    public McpRules Mcp { get; set; } = new();

    /// <summary>The folder of the AI work screen (docs/AI_WORK_PLAN.md); changed by AgentWorkService only.</summary>
    public string? AgentWorkspace { get; set; }

    /// <summary>A message next to the clock when an agent asks, is done or fails; changed by AgentWorkService only.</summary>
    public bool AgentNotify { get; set; } = true;

    /// <summary>How many issues the AI works on at the same time; changed by AgentRunService only.</summary>
    public int AgentParallel { get; set; } = 2;

    /// <summary>Repository → whether an issue gets a copy of its own. One that is missing gets one unless it is huge (GitWorktrees.IsHuge).</summary>
    public Dictionary<string, bool> AgentSplit { get; set; } = [];
    public const int MaxAgentParallel = 4;
}

/// <summary>Toolkit's MCP server (Services/Ai/Mcp). It also needs <see cref="AiRules.Enabled"/>: one switch stops everything.</summary>
public sealed class McpRules
{
    public bool Enabled { get; set; }

    /// <summary>Names of Infrastructure/Ai/Mcp/McpTools the person turned off.</summary>
    public List<string> ToolsOff { get; set; } = [];
}

/// <summary>How the AI's hours compared with the person's own estimates on finished subtasks.</summary>
/// <param name="MineError">How far the person's estimates were from the logged hours on average, in hours.</param>
/// <param name="Same">Subtasks whose logged hours equal the estimate exactly: many of them make the comparison weak.</param>
/// <param name="Passed">Opens the suggestions for several parents at once, for this model only.</param>
public sealed record AiEstimateTrial(DateTime At, int ConnectionId, string Model, int Count, decimal MineError, decimal AiError, int Same, bool Passed);

/// <summary>A connection as the page shows it. Never carries the key.</summary>
public sealed record AiConnectionView(
    int Id,
    string Name,
    string Kind,
    string? BaseUrl,
    string Model,
    string? Effort,
    bool HasSecret,
    bool Enabled,
    DateTime? CheckedAt,
    string? CheckResult,
    string? CheckMessage);

/// <summary>The connection form. An empty secret keeps the saved one.</summary>
public sealed class AiConnectionInput
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? Kind { get; set; }
    public string? BaseUrl { get; set; }
    public string? Model { get; set; }
    public string? Effort { get; set; }
    public string? Secret { get; set; }
}

public sealed record AiModelView(string Id, string Name);

/// <summary>What a check found: whether the service accepted the key and knows the model, and its models.</summary>
public sealed record AiCheckView(bool Ok, string Message, IReadOnlyList<AiModelView> Models);

/// <summary>Requests of the last 30 days, per connection and model.</summary>
/// <param name="CostUsd">Estimated from the price list in Services/Ai/AiPricing.cs; null when a price is not known.</param>
/// <param name="OnPlan">Went through an agent CLI: it counts towards the person's own plan there, not per token.</param>
public sealed record AiUsageRow(string Connection, string Model, int Runs, int Failed, long InputTokens, long OutputTokens, long AverageMs, decimal? CostUsd, bool OnPlan);

/// <param name="Ready">AI is on and has a connection: the other screens show their AI buttons.</param>
/// <param name="Bulk">Suggestions for several parents at once are open.</param>
public sealed record AiReady(bool Ready, bool Bulk, int MaxParallel);

public sealed record AiState(AiReady Ready, AiRules Rules, IReadOnlyList<AiConnectionView> Connections, IReadOnlyList<AiUsageRow> Usage, int UsedToday);

public sealed class AiIdRequest
{
    public int Id { get; set; }
}

public sealed class AiEnableRequest
{
    public int Id { get; set; }
    public bool Enabled { get; set; }
}

public sealed class AiOrderRequest
{
    public List<int> Ids { get; set; } = [];
}

public sealed class AiTrialRequest
{
    public string? Text { get; set; }
    public int? ConnectionId { get; set; }
}

public sealed class AiRunRequest
{
    public string? PreviewId { get; set; }
    public int ConnectionId { get; set; }
}

/// <summary>Exactly what will be sent and to whom. Sending names the preview, never a text.</summary>
/// <param name="Adds">What the program in between adds by itself (agent CLIs); null for the others.</param>
public sealed record AiPreviewView(
    string Id,
    string Instructions,
    string Content,
    IReadOnlyDictionary<string, int> Masked,
    int ConnectionId,
    string ConnectionName,
    string Model,
    IReadOnlyList<string> Notes,
    string? Adds);

/// <param name="RunId">The request's own number (Domain/AiRun).</param>
/// <param name="Text">The answer of a feature without a form; the others answer in <paramref name="Answer"/>.</param>
/// <param name="Answer">One of the records in Services/Ai/AiAnswers.cs.</param>
/// <param name="Next">After a failure: the next enabled connection, offered to the person; Toolkit never switches by itself.</param>
public sealed record AiRunView(
    bool Ok,
    string? Text,
    object? Answer,
    string? Message,
    string? Model,
    long InputTokens,
    long OutputTokens,
    int DurationMs,
    decimal? CostUsd,
    AiNextConnection? Next,
    int RunId = 0);

public sealed class AiIssueRequest
{
    public string? Key { get; set; }

    /// <summary>The title typed for the new subtask.</summary>
    public string? Title { get; set; }
}

public sealed class AiWorklogRequest
{
    public string? Key { get; set; }

    /// <summary>yyyy-MM-dd.</summary>
    public string? Date { get; set; }
    public string? Spent { get; set; }

    /// <summary>What is in the text box now.</summary>
    public string? Text { get; set; }
}

public sealed class AiUsedRequest
{
    public int RunId { get; set; }
    public string? Estimate { get; set; }
}

/// <summary>One finished subtask of the estimate check, with the preview of what is asked about it.</summary>
public sealed record AiTrialItem(string Key, string Summary, decimal EstimateHours, decimal LoggedHours, AiPreviewView Preview);

/// <param name="Adds">As in <see cref="AiPreviewView"/>.</param>
public sealed record AiNextConnection(int Id, string Name, string Model, string? Adds);

/// <summary>An agent CLI as the page shows it.</summary>
/// <param name="Command">What the person runs to sign in; null while it is missing or already signed in.</param>
public sealed record AiCliView(string Kind, string? Path, string? Version, bool SignedIn, string? Command);

/// <param name="Ready">AI is on and has a connection.</param>
public sealed record AiAssistantPage(string BaseUrl, bool Ready, bool Auto);

public sealed class AiAssistantAskRequest
{
    /// <summary>Null starts a new conversation.</summary>
    public string? ConversationId { get; set; }
    public string? Question { get; set; }
}

public sealed class AiAssistantSendRequest
{
    public string? ConversationId { get; set; }
    public string? PreviewId { get; set; }
    public int ConnectionId { get; set; }
}

/// <summary>Where a question stands (Services/Ai/AiAssistantService.cs).</summary>
/// <param name="Kind">"preview": <see cref="Next"/> can be sent. "answer": done. "failed": <see cref="Run"/> says why; the same preview can be sent again.</param>
public sealed record AiAssistantStep(string ConversationId, string Kind)
{
    public const string Preview = "preview";
    public const string Answer = "answer";
    public const string Failed = "failed";

    /// <summary>The question as it is sent: masked.</summary>
    public string? Question { get; init; }

    /// <summary>What was just read, exactly as it goes out with the next step.</summary>
    public IReadOnlyList<Services.Ai.AiReadDone>? Reads { get; init; }
    public AiPreviewView? Next { get; init; }
    public string? Text { get; init; }

    /// <summary>Issue keys of the answer that were in the question or came from Jira.</summary>
    public IReadOnlyList<string>? Keys { get; init; }

    /// <summary>Issue keys the model wrote that nothing it was given has.</summary>
    public IReadOnlyList<string>? UnknownKeys { get; init; }
    public AiRunView? Run { get; init; }
    public int CallsLeft { get; init; }
}

/// <param name="AiEnabled">AI itself is on; without it the server answers nobody.</param>
public sealed record McpState(bool AiEnabled, bool Enabled, IReadOnlyList<McpToolView> Tools, IReadOnlyList<McpClientView> Clients);

public sealed record McpToolView(string Name, bool Enabled);

/// <summary>An AI app that may ask. Never carries its token.</summary>
public sealed record McpClientView(int Id, string Name, string App, DateTime CreatedAt, DateTime? LastUsedAt, string? LastTool, int Calls);

public sealed class McpClientInput
{
    public string? Name { get; set; }

    /// <summary>One of Constants/McpApps.</summary>
    public string? App { get; set; }
}

public sealed class McpToolRequest
{
    public string? Name { get; set; }
    public bool Enabled { get; set; }
}

/// <param name="Text">What to copy into the AI app, token included. Shown once.</param>
public sealed record McpSetupView(int Id, string App, string Text);

public sealed class AiFolderRequest
{
    public string? Path { get; set; }
}
