using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Web.ViewModels.Agents;

// The AI work screen (/ai-work.html, Controllers/AgentWorkController.cs, docs/AI_WORK_PLAN.md).

/// <param name="Workspace">Null until the person picked the folder.</param>
/// <param name="JiraBaseUrl">Null without a Jira connection: the screen then shows the dossiers alone.</param>
public sealed record AgentWorkPage(string? Workspace, string? JiraBaseUrl, bool HasWindowsDialog);

/// <summary>An issue as the list shows it. Content/js/agent-work-rules.js decides from this what comes next.</summary>
/// <param name="Workflow"><see cref="AgentWorkflow"/> id.</param>
/// <param name="Steps">State of each step from 0 on (<see cref="DossierStates"/>); how many depends on the workflow.</param>
/// <param name="Waiting">Decisions nobody answered yet.</param>
/// <param name="Unsettled">Decisions the AI has not taken over yet, answered ones among them.</param>
/// <param name="Mine">Tests the person runs.</param>
/// <param name="LastFailed">The last command of the log failed.</param>
/// <param name="Problems">What could not be read (AgentWork.Problem.*).</param>
public sealed record AgentWorkRow(
    string Key, string Title, string Workflow, IReadOnlyList<string> Sources, DateTime ChangedAt, IReadOnlyList<string> Steps,
    int Decisions, int Waiting, int Unsettled, int Mine, int MinePassed, int MineFailed, int Criteria, int Scope, bool Locked, bool LastFailed, IReadOnlyList<string> Problems);

/// <param name="Rows">Null when nothing changed since the stamp the page sent.</param>
public sealed record AgentWorkList(string Stamp, IReadOnlyList<AgentWorkRow>? Rows, int Skipped);

/// <param name="Size">In bytes.</param>
/// <param name="Readable">Text the page can show.</param>
public sealed record AgentWorkFile(string Name, long Size, DateTime ChangedAt, bool Readable);

/// <param name="Keys">Other issues, not verified yet, whose scope has the same file.</param>
public sealed record AgentWorkShared(string Repo, string Path, IReadOnlyList<string> Keys);

/// <param name="Folder">The issue's folder in full.</param>
/// <param name="Place">The same, shown from TASK on.</param>
/// <param name="Versions">What the files are, by name; sent back with what the person writes.</param>
/// <param name="Copies">The files as they were before Toolkit wrote into them.</param>
/// <param name="Attachments">What lies in its attachments folder.</param>
/// <param name="Checks">Scripts that are only to look, with the words in them that change something.</param>
public sealed record AgentWorkDetail(
    AgentWorkRow Row, string Folder, string Place, Dossier Dossier, IReadOnlyList<AgentWorkFile> Files, IReadOnlyList<AgentWorkShared> Shared,
    IReadOnlyDictionary<string, string> Versions, IReadOnlyList<DossierCopy> Copies, IReadOnlyList<AgentWorkFile> Attachments, IReadOnlyList<AgentWorkScript> Checks);

public sealed record AgentWorkScript(string Name, IReadOnlyList<string> Writes);

public sealed record AgentWorkText(string Name, string Text);

/// <param name="InScope">Null when the issue has no scope to compare with.</param>
public sealed record AgentWorkChange(GitFile File, bool? InScope, IReadOnlyList<string> Shared);

public sealed record AgentWorkCommit(string Hash, DateTime At, string Subject, IReadOnlyList<AgentWorkChange> Files);

/// <param name="Branch">Null when the repository is not in the workspace or git cannot read it.</param>
/// <param name="IsOwn">The open changes are those of the issue's own copy.</param>
public sealed record AgentWorkRepo(string Repo, string? Branch, IReadOnlyList<AgentWorkChange> Files, IReadOnlyList<AgentWorkCommit> Commits, bool IsOwn = false);

public sealed record AgentWorkCheck(string Workspace, IReadOnlyList<WorkspaceCheckItem> Items);

/// <summary>What Jira says of an issue; the page keeps it in the browser.</summary>
/// <param name="Mine">Assigned to the person who is signed in to Jira.</param>
/// <param name="DueDate">yyyy-MM-dd, or null.</param>
/// <param name="Subtasks">Everybody's, in the order they were made.</param>
public sealed record AgentWorkJira(
    string Key, string Summary, string Status, string StatusCategory, string IssueType, string Priority, string Assignee, bool Mine, string? DueDate, int DaysLate, decimal? EstimateHours, decimal LoggedHours,
    IReadOnlyList<AgentWorkSubtask> Subtasks);

public sealed record AgentWorkSubtask(
    string Key, string Summary, string Status, string StatusCategory, string Assignee, bool Mine, string? DueDate, int DaysLate, decimal? EstimateHours, decimal LoggedHours);

/// <param name="Issues">Those of the list and those the page asked for by key; one that Jira does not show is missing.</param>
/// <param name="Listed">Keys of the person's issues, or of the ones the query found.</param>
public sealed record AgentWorkJiraList(IReadOnlyList<AgentWorkJira> Issues, IReadOnlyList<string> Listed, bool Truncated, IReadOnlyList<string> Warnings);

/// <summary>What the person chose for an issue.</summary>
/// <param name="Workflow">Empty while nothing was picked.</param>
/// <param name="Target">The step a batch still goes to; null without one.</param>
/// <param name="ClosedAt">Set when they are done with it, whatever its files say.</param>
public sealed record AgentWorkChoice(string Key, string Workflow, IReadOnlyList<string> Sources, int? PromptId, int? Target, DateTime? ClosedAt);

public sealed record AgentWorkPrompt(int Id, string Name);

/// <param name="Prompts">The person's prompts that can go along with an order as they are.</param>
public sealed record AgentWorkChoices(IReadOnlyList<AgentWorkChoice> Issues, IReadOnlyList<AgentWorkPrompt> Prompts);

public sealed class AgentWorkChoiceRequest
{
    public string? Key { get; set; }
    public string? Workflow { get; set; }
    public List<string>? Sources { get; set; }
    public int? PromptId { get; set; }

    /// <summary>Forgets the rest of a batch.</summary>
    public bool EndBatch { get; set; }
    public bool Closed { get; set; }
}

public sealed class AgentWorkFolderRequest
{
    public string? Path { get; set; }
}

public sealed class AgentWorkCreateRequest
{
    public string? Path { get; set; }

    /// <summary>What the person picked: "agents", "prompts", "template", "six", "three", "roles".</summary>
    public List<string>? Groups { get; set; }
}

/// <summary>One thing an agent did (Domain/AgentEvent).</summary>
public sealed record AgentWorkEvent(long Id, int Session, DateTime At, string Kind, string Text, bool? Ok, int? DurationMs);

/// <param name="Said">What it asks the person, while it waits.</param>
/// <param name="Last">The last thing it did, or does while <see cref="AgentWorkEvent.Ok"/> is null.</param>
public sealed record AgentWorkSession(
    int Id, string? Key, string LinkedBy, string Folder, string? Steps, string State, string? Reason, string? Said, DateTime StartedAt, DateTime TurnAt, DateTime LastAt, AgentWorkEvent? Last);

/// <param name="LastSignalAt">When an agent last reported anything.</param>
/// <param name="Sessions">Null when nothing happened since the version the page sent; the same for <paramref name="Runs"/>.</param>
/// <param name="Runs">What the person started here, newest first.</param>
/// <param name="Paused">Why the queue stands still.</param>
/// <param name="Targets">Issue → the step its batch goes to.</param>
public sealed record AgentWorkLive(string Version, DateTime? LastSignalAt, IReadOnlyList<AgentWorkSession>? Sessions, IReadOnlyList<AgentWorkRun>? Runs = null, string? Paused = null, IReadOnlyDictionary<string, int>? Targets = null);

/// <summary>A run of the AI that was started here (Domain/AgentRun).</summary>
/// <param name="Request">What it waits for.</param>
/// <param name="Answer">The AI's last words; empty after Toolkit was closed.</param>
/// <param name="ByItself">Started after another run, not by the person.</param>
public sealed record AgentWorkRun(
    int Id, string Key, string Workflow, string Steps, string Command, string State, string? Reason, string SessionId, DateTime QueuedAt, DateTime? StartedAt, DateTime? EndedAt,
    AgentRunRequest? Request, string Answer, AgentRunReport? Report, bool Follow, bool ByItself);

/// <param name="Repos">The repositories of the work folder.</param>
/// <param name="Workflows">The ones whose prompts are in the work folder.</param>
/// <param name="Parallel">How many issues are worked on at once.</param>
/// <param name="Splits">Which repositories an issue gets a copy of its own of.</param>
public sealed record AgentWorkRunner(AgentRunner Program, IReadOnlyList<string> Repos, string? Paused, IReadOnlyList<string> Workflows, int Parallel, IReadOnlyList<AgentWorkSplit> Splits);

/// <param name="IsHuge">A copy takes many minutes; without a choice of the person it gets none.</param>
public sealed record AgentWorkSplit(string Repo, bool Split, bool IsHuge);

public sealed class AgentWorkSettingsRequest
{
    public int Parallel { get; set; }

    /// <summary>The repositories an issue gets a copy of its own of.</summary>
    public List<string>? Split { get; set; }
}

/// <summary>An issue's own copy of a repository.</summary>
/// <param name="From">The branch it was made from.</param>
/// <param name="ReturnedTo">The branch its changes were brought to; null while they were not.</param>
/// <param name="IsNewer">It was worked on after that.</param>
/// <param name="NotCommitted">Files that were brought back and are in no commit as they were.</param>
public sealed record AgentWorkBranch(string Repo, string Folder, string From, IReadOnlyList<AgentWorkBranchFile> Files, string? ReturnedTo, DateTime? ReturnedAt, bool IsNewer, IReadOnlyList<string> NotCommitted);

public sealed record AgentWorkBranchFile(string Path, bool InScope);

/// <param name="Done">False: nothing was changed, <paramref name="Repos"/> says what would be or what is in the way.</param>
public sealed record AgentWorkReturn(bool Done, IReadOnlyList<AgentWorkReturnRepo> Repos);

/// <param name="Into">The branch the person is on now.</param>
/// <param name="Problem">"conflict", "dirty", "busy", "none", or null when it can be done.</param>
/// <param name="Files">What it touches there, or with a problem what is in the way.</param>
/// <param name="Changes">Everything the copy changed.</param>
/// <param name="Picked">What of it is brought back.</param>
public sealed record AgentWorkReturnRepo(string Repo, string From, string Into, string? Problem, IReadOnlyList<string> Files, IReadOnlyList<AgentWorkBranchFile> Changes, IReadOnlyList<string> Picked);

public sealed class AgentWorkReturnRequest
{
    public string? Key { get; set; }

    /// <summary>Repository → files to bring back; null takes those of the scope.</summary>
    public Dictionary<string, List<string>>? Files { get; set; }

    /// <summary>False only tries.</summary>
    public bool Apply { get; set; }
}

public sealed class AgentWorkRemoveRequest
{
    public string? Key { get; set; }

    /// <summary>Also when the changes are in no commit.</summary>
    public bool Anyway { get; set; }
}

public sealed class AgentWorkBranchRequest
{
    public string? Key { get; set; }
    public string? Repo { get; set; }
}

/// <param name="From">Issues begun since then (UTC); null for all.</param>
/// <param name="Enough">So many verified issues on each side before the figures say something.</param>
/// <param name="Sides">One per workflow, Docs-as-State first.</param>
public sealed record AgentWorkCompare(DateTime? From, int Enough, IReadOnlyList<AgentWorkflowFigures> Sides, IReadOnlyList<AgentIssueFigures> Issues);

public sealed class AgentWorkRunRequest
{
    public string? Key { get; set; }

    /// <summary>Empty takes the ones of the issue's files.</summary>
    public List<string>? Sources { get; set; }
    public string? Steps { get; set; }
    public string? Question { get; set; }

    /// <summary>A prompt of the person that goes along with the question.</summary>
    public int? PromptId { get; set; }

    /// <summary>For a new issue; one that has files keeps its own.</summary>
    public string? Workflow { get; set; }

    /// <summary>How many steps to do, this one counted. 0 leaves the batch as it is: it goes on when there is one.</summary>
    public int Count { get; set; }
}

public sealed class AgentWorkReplyRequest
{
    public int Run { get; set; }
    public string? Id { get; set; }
    public bool Allow { get; set; }
    public Dictionary<string, string>? Answers { get; set; }
    public string? Note { get; set; }
}

/// <param name="Id">Null for all runs, where that is allowed.</param>
public sealed record AgentWorkRunIdRequest(int? Id);

/// <param name="Notify">Messages next to the clock are on.</param>
public sealed record AgentWorkHook(AgentHookStatus Status, bool Notify);

public sealed class AgentWorkHookRequest
{
    /// <summary>The settings file the person was shown (AgentHookStatus.Version).</summary>
    public string? Version { get; set; }
    public bool Connect { get; set; }
}

public sealed class AgentWorkNotifyRequest
{
    public bool On { get; set; }
}

/// <summary>The person's answer to a decision.</summary>
public sealed class AgentWorkAnswer
{
    public string? Id { get; set; }
    public int Line { get; set; }

    /// <summary>"yes", "add" (yes, and the note too), "other" (the note instead), "na" (does not apply, the note says why); empty takes the answer back.</summary>
    public string? Choice { get; set; }

    public string? Note { get; set; }
}

public sealed class AgentWorkAnswersRequest
{
    public string? Key { get; set; }

    /// <summary>The file the page showed (AgentWorkDetail.Versions).</summary>
    public string? Version { get; set; }

    public List<AgentWorkAnswer>? Answers { get; set; }
}

/// <summary>The result of a test the person ran.</summary>
public sealed class AgentWorkResultRequest
{
    public string? Key { get; set; }
    public string? Version { get; set; }
    public string? Id { get; set; }
    public int Line { get; set; }
    public bool Passed { get; set; }

    /// <summary>What went wrong; needed when the test failed.</summary>
    public string? Note { get; set; }
}

public sealed class AgentWorkRestoreRequest
{
    public string? Key { get; set; }
    public string? Version { get; set; }

    /// <summary>The copy (DossierCopy.Name).</summary>
    public string? Name { get; set; }
}

public sealed class AgentWorkJiraRequest
{
    /// <summary>Empty for the person's own issues and those with a subtask of theirs.</summary>
    public string? Jql { get; set; }

    /// <summary>With a query: only what is theirs too.</summary>
    public bool MineOnly { get; set; }

    /// <summary>Issues that have files: their statuses are read whether they are listed or not.</summary>
    public List<string>? Keys { get; set; }
}
