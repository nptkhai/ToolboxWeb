using System.Globalization;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// The ways an issue can be worked on (docs/AI_WORK_PLAN.md, section 14). All write the same files,
/// so one reader and one screen serve them; they differ in where the work is cut into steps and in
/// the words that start one. An issue keeps the workflow it began with. Steps are counted from 1;
/// how the person and the prompts call them is the label ("2a" is the second step of three).
/// </summary>
public sealed partial class AgentWorkflow
{
    public const string DocsId = "docs";
    public const string SixId = "six";
    public const string ThreeId = "three";

    /// <summary>Asks the AI about one of its questions, without going on.</summary>
    public const string AskWord = "ask";
    private const string ApproveWord = "approve";

    /// <summary>Docs-as-State: "edu ABC-101 Bước 1,2,3" (AGENTS.md of the workspace).</summary>
    public static readonly AgentWorkflow Docs = new(DocsId, string.Empty, ["1", "2", "3", "4", "5"], plan: 3, code: 4, verify: 5, handover: 0, "3 confirm", DocsOrders());

    /// <summary>The six steps: "Làm theo TASK\prompts-6-buoc: ABC-101, repo edu, bước 2".</summary>
    public static readonly AgentWorkflow Six = new(SixId, "prompts-6-buoc", ["1", "2", "3", "4", "5", "6"], plan: 3, code: 4, verify: 5, handover: 6, "3", SixOrders());

    /// <summary>The three steps for finding and fixing an error; the second one has two halves.</summary>
    public static readonly AgentWorkflow Three = new(ThreeId, "prompts-3-buoc", ["1", "2a", "2b", "3"], plan: 2, code: 3, verify: 0, handover: 4, "2a", ThreeOrders());

    public static IReadOnlyList<AgentWorkflow> All { get; } = [Docs, Six, Three];

    private readonly Regex _orders;

    private AgentWorkflow(string id, string folder, string[] labels, int plan, int code, int verify, int handover, string confirm, Regex orders)
    {
        (Id, Folder, Labels, Plan, Code, Verify, Handover, Confirm, _orders) = (id, folder, labels, plan, code, verify, handover, confirm, orders);
    }

    public string Id { get; }

    /// <summary>The folder with its prompts, under TASK; empty for Docs-as-State, whose rules are in AGENTS.md.</summary>
    public string Folder { get; }

    /// <summary>What the steps are called, the first one first.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <summary>The step that ends with the scope the person approves.</summary>
    public int Plan { get; }

    public int Code { get; }

    /// <summary>0 when the AI has no check of its own.</summary>
    public int Verify { get; }

    /// <summary>0 when the texts for the commit are no step of their own.</summary>
    public int Handover { get; }

    public int Last => Labels.Count;

    /// <summary>The step after which the AI has nothing left to check.</summary>
    public int Checked => Verify > 0 ? Verify : Handover;

    /// <summary>The order that takes the person's answers over.</summary>
    public string Confirm { get; }

    /// <summary>The order that lets the AI write code.</summary>
    public string Approve => $"{Labels[Code - 1]} {ApproveWord}";

    /// <summary>The roles that work under the main session, and the only one that may write source.</summary>
    public bool HasRoles => this != Docs;

    /// <summary>What the log of an issue calls it.</summary>
    public string Mark => string.Create(CultureInfo.InvariantCulture, $"{(this == Six ? 6 : this == Three ? 3 : 0)}-step");

    public static AgentWorkflow? Find(string? id) => All.FirstOrDefault(x => x.Id == id);

    public static AgentWorkflow Of(string? id) => Find(id) ?? Docs;

    /// <summary>Whether Toolkit may start this.</summary>
    public bool Allows(string order) => _orders.IsMatch(order);

    /// <summary>The step an order ends with; 0 for none of this workflow.</summary>
    public int StepOf(string order)
    {
        var label = order.Split(' ')[0].Split(',')[^1];
        for (var i = 0; i < Labels.Count; i++)
        {
            if (Labels[i] == label)
            {
                return i + 1;
            }
        }

        return 0;
    }

    public static bool IsAsk(string order) => order.EndsWith(" " + AskWord, StringComparison.Ordinal);

    /// <summary>What is typed for the person: the workflow's own command, and nothing else.</summary>
    public string Command(IReadOnlyList<string> sources, string key, string order)
    {
        var repos = string.Join(',', sources);
        return this == Docs
            ? string.Create(CultureInfo.InvariantCulture, $"{(repos.Length == 0 ? string.Empty : repos + " ")}{key} Bước {order}")
            : string.Create(CultureInfo.InvariantCulture, $@"Làm theo {AgentWorkspace.TaskFolder}\{Folder}: {key}{(repos.Length == 0 ? string.Empty : ", repo " + repos)}, bước {order.Replace(" " + AskWord, " hỏi lại", StringComparison.Ordinal)}");
    }

    /// <summary>What stands above the person's words when they go along with an order.</summary>
    public string WordsFor(string order) =>
        IsAsk(order) ? "Người dùng hỏi lại:"
        : order == Approve ? "Góp ý của người dùng sau khi kiểm tra:"
        : StepOf(order) == Plan ? "Góp ý của người dùng về hướng làm:"
        : "Lời nhắn của người dùng:";

    /// <summary>
    /// The next order of a batch after this one is over; null when the person comes next, when
    /// anything is not as it should be, or when the batch ends here. Never the approval: code is
    /// always asked for.
    /// </summary>
    /// <param name="target">The step the batch goes to.</param>
    public string? Next(Dossier dossier, string order, int target)
    {
        bool Over(int step) => dossier.StateOf(step) is DossierStates.Done or DossierStates.Skipped;
        var done = StepOf(order);
        if (done == 0 || IsAsk(order) || !Over(done) || dossier.Problems.Count > 0 || dossier.Steps.Any(x => x.State == DossierStates.Blocked))
        {
            return null;
        }

        var next = done + 1;
        while (next <= Last && Over(next))
        {
            next++;
        }

        if (next > Math.Min(target, Last) || next == Code)
        {
            return null;
        }

        if (next < Code)
        {
            return Enumerable.Range(1, next - 1).All(Over) && dossier.Decisions.All(x => x.IsSettled) ? Labels[next - 1] : null;
        }

        var fits = Over(Code) && dossier.Commands.LastOrDefault()?.State != DossierStates.Failed
            // The texts for the commit wait for what the person tried out; without a test of theirs they look first all the same.
            && (next != Handover || (dossier.Tests.Any(x => x.Who == "user") && dossier.Tests.All(x => x.Who != "user" || x.State is DossierStates.Passed or DossierStates.Skipped)));
        return fits ? Labels[next - 1] : null;
    }

    /// <summary>The batch came to where it was to go: the step is over, or what it plans waits for the approval.</summary>
    public bool Reached(Dossier dossier, int target) =>
        dossier.StateOf(target) is DossierStates.Done or DossierStates.Skipped || (target == Plan && dossier.StateOf(target) == DossierStates.Ready);

    // One step at a time, or those before code in order as the person may type them; the confirmation and the approval.
    [GeneratedRegex(@"^(?:1|2|3|1,2|2,3|1,2,3|2 confirm|3 confirm|4 approve|5)\z")]
    private static partial Regex DocsOrders();

    [GeneratedRegex(@"^(?:1|2|2 ask|3|4 approve|5|6)\z")]
    private static partial Regex SixOrders();

    [GeneratedRegex(@"^(?:1|2a|2a ask|2b approve|3)\z")]
    private static partial Regex ThreeOrders();
}
