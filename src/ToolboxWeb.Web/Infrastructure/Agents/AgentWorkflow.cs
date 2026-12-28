using System.Globalization;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// The two ways an issue can be worked on (docs/AI_WORK_PLAN.md, stage 4). Both write the same files,
/// so one reader and one screen serve them; they differ in where the work is cut into steps and in
/// the words that start one. An issue keeps the workflow it began with.
/// </summary>
public sealed partial class AgentWorkflow
{
    public const string DocsId = "docs";
    public const string EightId = "eight";

    /// <summary>The folder with the prompts of the eight steps, under TASK.</summary>
    public const string EightFolder = "prompts-8-buoc";

    /// <summary>Docs-as-State: "edu ABC-101 Bước 1,2,3" (AGENTS.md of the workspace).</summary>
    public static readonly AgentWorkflow Docs = new(DocsId, plan: 3, code: 4, verify: 5, last: 5, "4 approve", DocsOrders());

    /// <summary>The eight steps: "Làm theo TASK\prompts-8-buoc: ABC-101, repo edu, bước 1,2,3".</summary>
    public static readonly AgentWorkflow Eight = new(EightId, plan: 4, code: 5, verify: 6, last: 8, "5 approve", EightOrders());

    private readonly Regex _orders;

    private AgentWorkflow(string id, int plan, int code, int verify, int last, string approve, Regex orders)
    {
        (Id, Plan, Code, Verify, Last, Approve, _orders) = (id, plan, code, verify, last, approve, orders);
    }

    public string Id { get; }

    /// <summary>The step that ends with the scope the person approves.</summary>
    public int Plan { get; }

    public int Code { get; }
    public int Verify { get; }
    public int Last { get; }

    /// <summary>The order that lets the AI write code.</summary>
    public string Approve { get; }

    public static AgentWorkflow? Find(string? id) => id == DocsId ? Docs : id == EightId ? Eight : null;

    public static AgentWorkflow Of(string? id) => Find(id) ?? Docs;

    /// <summary>Whether Toolkit may start these steps.</summary>
    public bool Allows(string steps) => _orders.IsMatch(steps);

    /// <summary>What is typed for the person: the workflow's own command, and nothing else.</summary>
    public string Command(IReadOnlyList<string> sources, string key, string steps)
    {
        var repos = string.Join(',', sources);
        return this == Eight
            ? string.Create(CultureInfo.InvariantCulture, $@"Làm theo {AgentWorkspace.TaskFolder}\{EightFolder}: {key}{(repos.Length == 0 ? string.Empty : ", repo " + repos)}, bước {steps}")
            : string.Create(CultureInfo.InvariantCulture, $"{(repos.Length == 0 ? string.Empty : repos + " ")}{key} Bước {steps}");
    }

    /// <summary>
    /// The steps the AI can go on with by itself once these are over; null when the person comes
    /// next, or when anything is not as it should be. Never the approval: code is always asked for.
    /// </summary>
    public string? Next(Dossier dossier, string steps)
    {
        bool Over(int step) => dossier.StateOf(step) is DossierStates.Done or DossierStates.Skipped;
        var last = steps.Length == 0 ? 0 : steps.Split(' ')[0].Split(',').Select(x => int.TryParse(x, CultureInfo.InvariantCulture, out var n) ? n : 0).Max();
        if (last == 0 || dossier.Problems.Count > 0 || dossier.Steps.Any(x => x.State == DossierStates.Blocked))
        {
            return null;
        }

        if (last < Plan)
        {
            return Enumerable.Range(1, last).All(Over) && dossier.Decisions.All(x => x.IsSettled) && !Over(Code) ? string.Join(',', Enumerable.Range(last + 1, Plan - last)) : null;
        }

        var failed = dossier.Commands.LastOrDefault()?.State == DossierStates.Failed;
        if (steps == Approve)
        {
            return Over(Code) && !failed && !Over(Verify) ? Verify.ToString(CultureInfo.InvariantCulture) : null;
        }

        // Nothing for the person to try out: the texts for the commit can be written at once.
        return this == Eight && last == Verify && Over(Verify) && !failed && !Over(Last) && dossier.Tests.All(x => x.Who != "user" || x.State is DossierStates.Passed or DossierStates.Skipped)
            ? Last.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    // The steps before code in order, the two confirmations, the approval and the check.
    [GeneratedRegex(@"^(?:1|2|3|1,2|2,3|1,2,3|2 confirm|3 confirm|4 approve|5)\z")]
    private static partial Regex DocsOrders();

    // Step 7 is the person's: nothing to run.
    [GeneratedRegex(@"^(?:1|2|3|4|1,2|2,3|3,4|1,2,3|2,3,4|1,2,3,4|5 approve|6|8)\z")]
    private static partial Regex EightOrders();
}
