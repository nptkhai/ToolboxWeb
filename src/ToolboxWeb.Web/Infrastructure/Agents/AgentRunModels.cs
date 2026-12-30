using System.Text.Json.Nodes;

namespace ToolboxWeb.Web.Infrastructure.Agents;

public static class AgentRunStates
{
    public const string Queued = "queued";

    /// <summary>The files are copied and the work folder is looked at, before the AI starts.</summary>
    public const string Preparing = "preparing";
    public const string Running = "running";

    /// <summary>The AI is done; the work folder is held against what it was.</summary>
    public const string Checking = "checking";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Stopped = "stopped";

    public static bool IsOver(string state) => state is Done or Failed or Stopped;
}

/// <summary>What the person asked for.</summary>
/// <param name="Command">The command of the workflow.</param>
/// <param name="Question">What the person wants looked into besides Jira, or changed in the direction; empty for nothing.</param>
/// <param name="Folder">The issue's folder; Step 1 may still have to make it.</param>
/// <param name="Scope">The approved files, for the approval only.</param>
/// <param name="Sources">The repositories, for the files an issue begins with.</param>
/// <param name="Whole">Repositories the run builds or writes in without a copy of its own: one run at a time.</param>
public sealed record AgentRunOrder(
    int Id, string UserId, string Key, string Steps, string Command, string Question, string SessionId, string Root, string Folder, IReadOnlyList<DossierPath> Scope,
    string Workflow = AgentWorkflow.DocsId, IReadOnlyList<string>? Sources = null, IReadOnlyList<string>? Whole = null)
{
    private static readonly IReadOnlyDictionary<string, string> NoCopies = new Dictionary<string, string>();

    /// <summary>Repositories that get a copy of their own before the run begins.</summary>
    public IReadOnlyList<string> Split { get; init; } = [];

    /// <summary>Repository → the issue's own copy of it. Known once the run begins.</summary>
    public IReadOnlyDictionary<string, string> Copies { get; init; } = NoCopies;

    /// <summary>
    /// What Claude Code is given. Docs-as-State counts only a bare command as one and asks for
    /// questions itself; the other workflows take the person's words along.
    /// </summary>
    public string Input => Workflow == AgentWorkflow.DocsId || Question.Length == 0 ? Command : $"{Command}\n\n{AgentWorkflow.Of(Workflow).WordsFor(Steps)}\n{Question}";
}

public sealed record AgentRunOption(string Label, string Description);

public sealed record AgentRunQuestion(string Question, string Header, bool Many, IReadOnlyList<AgentRunOption> Options);

/// <summary>What a run waits for: an answer to its questions, or a permission. Only in memory.</summary>
/// <param name="Tool">The tool that needs the permission; empty for questions.</param>
/// <param name="Text">The whole command or file, as the person has to judge it.</param>
/// <param name="Why">What the guard found in it.</param>
public sealed record AgentRunRequest(string Id, IReadOnlyList<AgentRunQuestion> Questions, string Tool, string Text, string Why);

/// <param name="Allow">For a permission; questions are always "allowed" with their answers.</param>
/// <param name="Answers">Question → the picked label or the person's own words.</param>
public sealed record AgentRunReply(bool Allow, IReadOnlyDictionary<string, string> Answers, string Note);

/// <summary>What is known of a run once it is over.</summary>
/// <param name="Changes">Everything that changed in the work folder meanwhile, but for the issue's own files.</param>
/// <param name="Denied">What the guard or the person refused.</param>
/// <param name="Backup">The folder with the files as they were.</param>
/// <param name="Unread">Repositories git could not read: nothing can be said of them.</param>
public sealed record AgentRunReport(IReadOnlyList<WorkspaceChange> Changes, IReadOnlyList<string> Denied, string Backup, IReadOnlyList<string> Unread);

/// <summary>What the page sees of a run that is not over, and for a while after.</summary>
/// <param name="Answer">The AI's last words, Markdown. Only in memory.</param>
public sealed record AgentRunLive(int Id, string State, AgentRunRequest? Request, string Answer);

/// <summary>What the runner learned from the program's output.</summary>
internal sealed class AgentRunOutput
{
    public string Answer { get; private set; } = string.Empty;
    public bool HasResult { get; private set; }
    public bool IsError { get; private set; }

    /// <summary>In US dollars, as if every token were paid for.</summary>
    public double? Cost { get; private set; }

    /// <summary>Kind of the error: rate_limit, authentication_failed, …; "host" when Toolkit could not be reached for questions.</summary>
    public string? Problem { get; private set; }

    /// <summary>Reads one line of "--output-format stream-json".</summary>
    /// <returns>False when the run must not go on.</returns>
    public bool Read(string line)
    {
        JsonObject? message;
        try
        {
            message = JsonNode.Parse(line) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return true;
        }

        switch (Text(message?["type"]))
        {
            case "system" when Text(message!["subtype"]) == "init":
                // Without the place that answers, a question would be refused in the person's name.
                var host = (message["mcp_servers"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => Text(x["name"]) == AgentRunProgram.Server);
                if (Text(host?["status"]) != "connected")
                {
                    Problem = "host";
                    return false;
                }

                break;
            case "assistant" when message!["parent_tool_use_id"] is null:
                Problem = Text(message["error"]) ?? Problem;
                var words = string.Concat(((message["message"] as JsonObject)?["content"] as JsonArray ?? []).OfType<JsonObject>().Where(x => Text(x["type"]) == "text").Select(x => Text(x["text"])));
                if (words.Trim().Length > 0)
                {
                    Answer = words.Trim();
                }

                break;
            case "result":
                HasResult = true;
                Cost = message!["total_cost_usd"] is JsonValue cost && cost.TryGetValue<double>(out var dollars) && dollars >= 0 ? dollars : Cost;
                IsError = message!["is_error"] is JsonValue error && error.TryGetValue<bool>(out var failed) && failed;
                if (Text(message["result"]) is { Length: > 0 } result)
                {
                    Answer = result.Trim();
                }

                break;
        }

        return true;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
