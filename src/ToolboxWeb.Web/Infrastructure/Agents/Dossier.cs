namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>What a step, a test or a command says, told from the words the workflow writes ("Done (rerun)", "**Passed**").</summary>
public static class DossierStates
{
    public const string Done = "done";
    public const string Ready = "ready";
    public const string Blocked = "blocked";
    public const string Pending = "pending";
    public const string Skipped = "skipped";
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string NotRun = "none";

    /// <summary>Words no rule knows. Shown as they are, never guessed.</summary>
    public const string Unknown = "unknown";
}

/// <summary>The files of one issue as text; null for a file that is not there.</summary>
public sealed record DossierFiles(string? Requirement, string? Plan, string? Log, string? Tests, string? Subtasks = null);

/// <summary>Where paths in a dossier are resolved: the workspace folder and the names of the repositories in it.</summary>
public sealed record DossierPlaces(string Root, IReadOnlyCollection<string> Repos);

/// <param name="Text">The status as written.</param>
public sealed record DossierStep(int Number, string State, string Text, string CompletedAt, string Result);

public sealed record DossierCriterion(string Id, string Text, string Status, string Source);

/// <param name="Name">The label as the dossier writes it.</param>
public sealed record DossierField(string Name, string Value);

/// <summary>A DEC-xx question or a MAP-xx mapping with the person's answer under it.</summary>
/// <param name="Status">Open, Proposed, Confirmed, Rejected or Not applicable; empty when the row could not be read.</param>
/// <param name="Ticked">[x]: the person agrees with the proposal.</param>
/// <param name="Line">The answer's line in 02-analysis-and-plan.md, counted from 1; 0 when the row could not be read.</param>
public sealed record DossierDecision(
    string Id, string Topic, string? Question, string? Proposal, string? Evidence, bool Required,
    IReadOnlyList<DossierField> More, string Status, bool Ticked, string Note, int Line)
{
    public bool IsSettled => Status is "Confirmed" or "Not applicable";

    /// <summary>Something was answered, though the AI may not have taken it over yet (Bước 3 confirm).</summary>
    public bool IsAnswered => IsSettled || ((Ticked || Note.Length > 0) && Status != "Rejected");
}

/// <summary>A file, a database object or a script that is named in a dossier.</summary>
/// <param name="Repo">Empty when the text does not say which repository.</param>
/// <param name="Kind">"file", "script" (in the issue's own folder) or "db".</param>
public sealed record DossierPath(string Repo, string Path, string Kind)
{
    public const string File = "file";
    public const string Script = "script";
    public const string Database = "db";
}

/// <summary>One row of the Implementation Preview.</summary>
/// <param name="Action">"will", "conditional", "read", "none" or "unknown".</param>
public sealed record DossierChange(string Action, string Repo, string Target, string Form, string Block, string Change, string Criteria, string Decision, IReadOnlyList<DossierPath> Paths);

/// <param name="Who">"user" when the person takes part in it, else "agent".</param>
/// <param name="Line">Its line in 04-test-cases.md, counted from 1.</param>
/// <param name="HasStatus">Its table has a column for the result; a few older files do not.</param>
public sealed record DossierTest(string Id, string Criteria, string Priority, string Who, string Executor, string Preparation, string Steps, string Expected, string State, string Status, string Evidence, int Line, bool HasStatus);

public sealed record DossierCommand(string Stage, string Command, string ExitCode, string State, string Status, string Notes);

/// <summary>A subtask the AI proposes (06-subtasks.md); only the person makes it in Jira.</summary>
/// <param name="Points">How hard it is, 1 to 5; null when the file does not say it.</param>
/// <param name="Hours">Null when it cannot be read.</param>
public sealed record DossierSubtask(string Title, string Work, int? Points, decimal? Hours, string Reason);

/// <summary>One issue of a workflow, read from its files (docs/AI_WORK_PLAN.md).</summary>
public sealed record Dossier
{
    public required string Key { get; init; }
    public string Title { get; init; } = string.Empty;

    /// <summary>How its steps are counted (<see cref="AgentWorkflow"/>).</summary>
    public string Workflow { get; init; } = AgentWorkflow.DocsId;

    [System.Text.Json.Serialization.JsonIgnore]
    public AgentWorkflow Flow => AgentWorkflow.Of(Workflow);

    /// <summary>The repositories the issue may touch, in the order of the command.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>The screen or form it is about.</summary>
    public string Target { get; init; } = string.Empty;

    public IReadOnlyList<DossierStep> Steps { get; init; } = [];
    public IReadOnlyList<DossierCriterion> Criteria { get; init; } = [];
    public IReadOnlyList<DossierDecision> Decisions { get; init; } = [];
    public IReadOnlyList<DossierChange> Preview { get; init; } = [];

    /// <summary>Paths of the approved Scope Lock; the rows the preview will change while there is no lock.</summary>
    public IReadOnlyList<DossierPath> Scope { get; init; } = [];

    /// <summary>The Scope Lock stands and the answers were taken over (in Docs-as-State the confirmation hash is there).</summary>
    public bool IsLocked { get; init; }

    /// <summary>Files the log says were changed.</summary>
    public IReadOnlyList<DossierPath> Changed { get; init; } = [];

    public IReadOnlyList<DossierTest> Tests { get; init; } = [];
    public IReadOnlyList<DossierCommand> Commands { get; init; } = [];

    public IReadOnlyList<DossierSubtask> Proposed { get; init; } = [];

    /// <summary>What could not be read: codes the page has words for (AgentWork.Problem.*).</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public string StateOf(int step) => Steps.FirstOrDefault(x => x.Number == step)?.State ?? DossierStates.Unknown;
}
