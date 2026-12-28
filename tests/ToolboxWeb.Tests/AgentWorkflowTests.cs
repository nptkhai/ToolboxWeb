using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>
/// The two workflows (docs/AI_WORK_PLAN.md, stage 4): their commands, what the AI goes on with by
/// itself, the files a new work folder gets, and the figures they are held against each other with.
/// </summary>
public sealed class AgentWorkflowTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-flow-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ------------------------------------------------------------------ commands

    [Fact]
    public void Each_workflow_has_its_own_command()
    {
        Assert.Equal("edu,web ABC-1 Bước 1,2,3", AgentWorkflow.Docs.Command(["edu", "web"], "ABC-1", "1,2,3"));
        Assert.Equal("ABC-1 Bước 4 approve", AgentWorkflow.Docs.Command([], "ABC-1", "4 approve"));
        Assert.Equal(@"Làm theo TASK\prompts-8-buoc: ABC-1, repo edu,web, bước 1,2,3", AgentWorkflow.Eight.Command(["edu", "web"], "ABC-1", "1,2,3"));
        Assert.Equal(@"Làm theo TASK\prompts-8-buoc: ABC-1, bước 5 approve", AgentWorkflow.Eight.Command([], "ABC-1", "5 approve"));
        Assert.True(AgentWorkflow.Eight.Allows(AgentWorkflow.Eight.Approve) && AgentWorkflow.Docs.Allows(AgentWorkflow.Docs.Approve));
        // Code never without the approval, and never a step the person does.
        Assert.All(new[] { "5", "7", "4 approve", "3 confirm", "1,3", "4,5", "1,2,3,4,5", "" }, x => Assert.False(AgentWorkflow.Eight.Allows(x), x));
        Assert.All(new[] { "4", "6", "8", "5 approve", "3,4", "" }, x => Assert.False(AgentWorkflow.Docs.Allows(x), x));
    }

    [Theory]
    [InlineData(@"Làm theo TASK\prompts-8-buoc: ABC-1, repo edu,web, bước 1,2,3", "ABC-1", "1,2,3")]
    [InlineData(@"làm theo TASK/prompts-8-buoc/README.md: abc-1, bước 5 approve", "ABC-1", "5 approve")]
    [InlineData("Làm theo `TASK\\prompts-8-buoc`: ABC-1, repo asc.ems.be , bước 4\n\nGóp ý của người dùng về hướng làm:\nXYZ-9 làm khác", "ABC-1", "4")]
    [InlineData("edu ABC-1 Bước 3 confirm", "ABC-1", "3 confirm")]
    public void A_session_is_known_by_the_command_of_either_workflow(string prompt, string key, string steps) =>
        Assert.Equal(new AgentCommand(key, steps, true), AgentSignalReader.CommandOf(prompt.Normalize(), _ => true));

    [Fact]
    public void The_command_Toolkit_sends_is_the_one_it_recognizes()
    {
        foreach (var flow in new[] { AgentWorkflow.Docs, AgentWorkflow.Eight })
        {
            foreach (var steps in new[] { "1", "1,2,3", flow.Approve })
            {
                Assert.Equal(new AgentCommand("ABC-1", steps, true), AgentSignalReader.CommandOf(flow.Command(["edu", "asc.ems.be"], "ABC-1", steps), _ => false));
            }
        }
    }

    // ------------------------------------------------------------------ what goes on by itself

    private static Dossier Issue(AgentWorkflow flow, string states, DossierDecision? decision = null, string command = DossierStates.Passed, DossierTest? test = null) => new()
    {
        Key = "ABC-1", Workflow = flow.Id, Decisions = decision is null ? [] : [decision], Tests = test is null ? [] : [test], Commands = [new DossierCommand("", "build", "0", command, "", "")],
        Steps = states.Select((x, n) => new DossierStep(n, x switch { 'd' => DossierStates.Done, 'r' => DossierStates.Ready, 'b' => DossierStates.Blocked, 's' => DossierStates.Skipped, _ => DossierStates.Pending }, "", "", "")).ToList()
    };

    private static DossierDecision Decision(string status, bool ticked = false, string note = "") => new("DEC-01", "", "", "", "", true, [], status, ticked, note, 1);

    private static DossierTest Test(string state) => new("TC-01", "AC-01", "", "user", "User", "", "", "", state, "", "", 1, true);

    [Fact]
    public void The_AI_goes_on_until_the_person_is_needed()
    {
        string? Docs(string states, string steps) => AgentWorkflow.Docs.Next(Issue(AgentWorkflow.Docs, states), steps);
        Assert.Equal("2,3", Docs("ddpppp", "1"));
        Assert.Equal("3", Docs("dddppp", "1,2"));
        Assert.Null(Docs("ddddpp", "1,2,3"));
        Assert.Null(Docs("dddrpp", "3 confirm"));
        Assert.Equal("5", Docs("dddrdp", "4 approve"));
        Assert.Null(Docs("dddrdd", "5"));
        // Not done as told, stopped, or already behind it.
        Assert.Null(Docs("dppppp", "1"));
        Assert.Null(Docs("ddbppp", "1,2"));
        Assert.Null(Docs("dddrpp", "4 approve"));
        Assert.Null(Docs("dddrdd", "4 approve"));

        string? Eight(string states, string steps, DossierTest? test = null) => AgentWorkflow.Eight.Next(Issue(AgentWorkflow.Eight, states, test: test), steps);
        Assert.Equal("2,3,4", Eight("pdppppppp", "1"));
        // No question for the person: the direction follows at once.
        Assert.Equal("4", Eight("pdddppppp", "1,2,3"));
        Assert.Null(Eight("pddbppppp", "1,2,3"));
        Assert.Null(Eight("pdddrpppp", "4"));
        Assert.Equal("6", Eight("pdddrdppp", "5 approve"));
        Assert.Null(Eight("pdddrddpp", "6", Test(DossierStates.NotRun)));
        Assert.Equal("8", Eight("pdddrddpp", "6", Test(DossierStates.Passed)));
        Assert.Equal("8", Eight("pdddrddpp", "6"));
        Assert.Null(Eight("pdddrdbpp", "6"));
        Assert.Null(Eight("pdddrdddd", "8"));
    }

    [Fact]
    public void Nothing_goes_on_over_a_failure_or_an_open_question()
    {
        Assert.Null(AgentWorkflow.Docs.Next(Issue(AgentWorkflow.Docs, "dddrdp", command: DossierStates.Failed), "4 approve"));
        Assert.Null(AgentWorkflow.Eight.Next(Issue(AgentWorkflow.Eight, "pdddppppp", Decision("Open")), "1,2,3"));
        // Answered, but nobody took the answer over yet.
        Assert.Null(AgentWorkflow.Eight.Next(Issue(AgentWorkflow.Eight, "pdddppppp", Decision("Open", ticked: true)), "1,2,3"));
        Assert.Null(AgentWorkflow.Docs.Next(Issue(AgentWorkflow.Docs, "ddpppp") with { Problems = ["stepWords"] }, "1"));
        // Every step it names may be started, and none of them writes code.
        foreach (var flow in new[] { AgentWorkflow.Docs, AgentWorkflow.Eight })
        {
            foreach (var steps in new[] { "1", "2", "1,2", "1,2,3", flow.Approve, "6" }.Where(flow.Allows))
            {
                foreach (var states in new[] { "ddpppppp", "dddppppp", "ddddpppp", "dddrdppp", "ddddrdpp", "ddddrddpp" })
                {
                    if (flow.Next(Issue(flow, states), steps) is { } next)
                    {
                        Assert.True(flow.Allows(next) && next != flow.Approve, $"{flow.Id} {states} {steps} → {next}");
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ the files

    [Fact]
    public void An_empty_folder_gets_what_it_lacks_and_nothing_is_replaced()
    {
        Directory.CreateDirectory(Path.Combine(_root, "TASK", "prompts"));
        File.WriteAllText(Path.Combine(_root, "AGENTS.md"), "my own rules");
        File.WriteAllText(Path.Combine(_root, "TASK", "prompts", "01-intake.md"), "my own step");
        Assert.Empty(AgentWorkspace.WorkflowsOf(_root));

        Assert.All(AgentTemplates.Create(_root, ["eight"]), x => Assert.StartsWith(@"TASK\prompts-8-buoc\", x));
        Assert.Equal([AgentWorkflow.EightId], AgentWorkspace.WorkflowsOf(_root));
        Assert.False(File.Exists(Path.Combine(_root, "TASK", "prompts", "02-impact-analysis.md")));

        AgentTemplates.Create(_root, ["agents", "prompts", "template"]);
        Assert.Equal([AgentWorkflow.DocsId, AgentWorkflow.EightId], AgentWorkspace.WorkflowsOf(_root));
        Assert.Equal(("my own rules", "my own step"), (File.ReadAllText(Path.Combine(_root, "AGENTS.md")), File.ReadAllText(Path.Combine(_root, "TASK", "prompts", "01-intake.md"))));
        Assert.Empty(AgentTemplates.Missing(_root));
        Assert.Empty(AgentTemplates.Create(_root, ["agents", "prompts", "template", "eight"]));

        var made = File.ReadAllBytes(Path.Combine(_root, "TASK", "prompts-8-buoc", "README.md"));
        Assert.Equal([0xEF, 0xBB, 0xBF], made[..3]);
        Assert.Equal(made.Count(x => x == '\n'), made.Zip(made.Skip(1)).Count(x => x is { First: (byte)'\r', Second: (byte)'\n' }));
        Assert.True(new AgentWorkspace().Check(_root).Where(x => x.Name != "repos").All(x => x.State == "ok"), "a new folder can be used at once");
    }

    [Fact]
    public void The_templates_name_no_folder_of_a_computer_and_every_file_of_the_steps()
    {
        Assert.Equal(["agents", "eight", "prompts", "template"], AgentTemplates.All.Select(x => x.Group).Distinct().Order());
        Assert.All(AgentTemplates.All, x => Assert.DoesNotMatch(@"[A-Za-z]:\\|ASC|DbConnection", x.Text));
        var readme = AgentTemplates.All.Single(x => x.Path == @"TASK\prompts-8-buoc\README.md").Text;
        Assert.All(AgentTemplates.All.Where(x => x.Path.StartsWith(@"TASK\prompts-8-buoc\") && char.IsAsciiDigit(Path.GetFileName(x.Path)[0]) && !x.Path.Contains(@"\mau\")), x => Assert.Contains($"`{Path.GetFileName(x.Path)}`", readme));
        Assert.Equal(8, Enumerable.Range(1, 8).Count(x => AgentTemplates.All.Any(y => y.Path.StartsWith($@"TASK\prompts-8-buoc\{x}-"))));
        // The sentence it teaches is the one Toolkit sends.
        Assert.Contains(AgentWorkflow.Eight.Command(["app", "web"], "ABC-101", "1,2,3"), readme);
    }

    private static string Template(string path) => AgentTemplates.All.Single(x => x.Path == path).Text.Replace("{{KEY}}", "ABC-1").Replace("\r\n", "\n");

    private static Dossier Read(string plan, string log, string? tests = null) =>
        DossierReader.Read("ABC-1", new DossierFiles(Template(@"TASK\prompts-8-buoc\mau\01-requirement.md"), plan, log, tests), new DossierPlaces(@"C:\work", ["app", "web"]));

    [Fact]
    public void An_issue_of_the_eight_steps_is_read_from_its_own_template()
    {
        var plan = Template(@"TASK\prompts-8-buoc\mau\02-analysis-and-plan.md");
        var log = Template(@"TASK\prompts-8-buoc\mau\03-execution-log.md");
        var empty = Read(plan, log);
        Assert.Equal((AgentWorkflow.EightId, 0, 0, false), (empty.Workflow, empty.Decisions.Count, empty.Scope.Count, empty.IsLocked));
        Assert.Empty(empty.Problems);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], empty.Steps.Select(x => x.Number));
        Assert.All(empty.Steps, x => Assert.Equal(DossierStates.Pending, x.State));

        // The block of 3-nghiep-vu.md and the rows of 4-chot-huong.md, filled in.
        var asked = plan.Replace("- Not evaluated.", "#### DEC-01 - STT\n\n- Exact question: Chạy lại từ 1?\n- Proposed/default: Có.\n- Required: Yes.\n- Evidence: Mẫu.\n\n| Status | Confirm | User response / note |\n|---|---|---|\n| Open | [ ] |  |");
        var waiting = Read(asked, log.Replace("| 3 - Business questions | Pending", "| 3 - Business questions | Blocked"));
        Assert.Equal((1, "Chạy lại từ 1?", false), (waiting.Decisions.Count, waiting.Decisions[0].Question, waiting.Decisions[0].IsAnswered));

        var ready = log.Replace("| 4 - Direction | Pending", "| 4 - Direction | Ready for approval");
        var scoped = asked.Replace("| Repository path | Symbol/function/DB object | Intended change |\n|---|---|---|", "| Repository path | Symbol/function/DB object | Intended change |\n|---|---|---|\n| `app\\Forms\\A.cs` | `Load()` | x |")
            .Replace("### Allowed New Files\n\n- None.", "### Allowed New Files\n\n- `web\\src\\new.ts`");
        Assert.False(Read(scoped, ready).IsLocked, "a question is open");
        var locked = Read(scoped.Replace("| Open | [ ] |  |", "| Confirmed | [x] |  |"), ready);
        Assert.True(locked.IsLocked, "the statuses say it, there is no hash");
        Assert.Equal([new DossierPath("app", @"Forms\A.cs", DossierPath.File), new DossierPath("web", @"src\new.ts", DossierPath.File)], locked.Scope);
    }

    [Fact]
    public void The_template_of_Docs_as_State_is_an_issue_of_that_workflow()
    {
        var d = DossierReader.Read("ABC-1", new DossierFiles(Template(@"TASK\ISSUE-001\01-requirement.md"), Template(@"TASK\ISSUE-001\02-analysis-and-plan.md"), Template(@"TASK\ISSUE-001\03-execution-log.md"), null), new DossierPlaces(@"C:\work", []));
        Assert.Equal((AgentWorkflow.DocsId, 0, false), (d.Workflow, d.Decisions.Count, d.IsLocked));
        Assert.Equal([0, 1, 2, 3, 4, 5], d.Steps.Select(x => x.Number));
        Assert.Empty(d.Problems);
    }

    // ------------------------------------------------------------------ the comparison

    private static readonly DateTime Start = new(2027, 1, 4, 2, 0, 0, DateTimeKind.Utc);

    private static AgentTurn Turn(string steps, double ordered, double from, double to, bool byItself = false, bool done = true, double waited = 0, int stray = 0, double? cost = null) =>
        new("ABC-1", steps, Start.AddMinutes(ordered), Start.AddMinutes(from), Start.AddMinutes(to), TimeSpan.FromMinutes(waited), byItself, done, stray, cost);

    [Fact]
    public void The_times_of_an_issue_are_split_between_the_person_and_the_AI()
    {
        var entry = new DossierEntry("x", Start, Start, 0, Issue(AgentWorkflow.Eight, "pdddrdppp", Decision("Confirmed", ticked: true), test: Test(DossierStates.Passed)), new Dictionary<string, string>());
        var figures = AgentComparison.Issue(entry,
        [
            Turn("1,2,3", 0, 5, 25, waited: 10, cost: 0.2),
            // Two hours later, then a wait in the queue that is nobody's.
            Turn("4", 145, 160, 170, cost: 0.1),
            Turn("5 approve", 200, 200, 210, done: false),
            Turn("5 approve", 210, 210, 220, stray: 2),
            Turn("6", 220, 221, 226, byItself: true),
            Turn("5 approve", 226, 226, 230),
            Turn("5", 0, 0, 1) with { Key = "ABC-2" }
        ]);
        Assert.Equal((6, 1, 2, 1, 1, 1), (figures.Turns, figures.Repeats, figures.Stray, figures.Questions, figures.Settled, figures.Agreed));
        // 10 asked + 120 + 30 waited for the next order; the step that followed by itself counts for nobody.
        Assert.Equal(160, figures.WaitHours!.Value * 60, 3);
        Assert.Equal(10 + 10 + 10 + 10 + 5 + 4, figures.WorkMinutes!.Value, 3);
        Assert.Equal(0.3, figures.Cost!.Value, 6);
        Assert.Equal((true, false, 1, 1), (figures.IsCoded, figures.IsVerified, figures.Tests, figures.TestsDone));
    }

    [Fact]
    public void What_was_not_measured_is_not_zero()
    {
        AgentIssueFigures Of(Dossier d, params AgentTurn[] turns) => AgentComparison.Issue(new DossierEntry("x", Start, Start, 0, d, new Dictionary<string, string>()), turns);
        var quiet = Of(Issue(AgentWorkflow.Docs, "dddrpp", Decision("Confirmed", note: "other"), test: Test(DossierStates.NotRun)));
        Assert.Equal((0, null, null, null, 0), (quiet.Turns, quiet.WaitHours, quiet.WorkMinutes, quiet.Cost, quiet.Tests));
        var busy = Of(Issue(AgentWorkflow.Docs, "dddrdd", test: Test(DossierStates.NotRun)), Turn("1,2,3", 0, 0, 60), Turn("4 approve", 180, 180, 200, stray: 1));
        var docs = AgentComparison.Sum(AgentWorkflow.DocsId, [quiet, busy]);
        Assert.Equal((2, 1, 2.0, 80.0, null, 1, 1), (docs.Issues, docs.Timed, docs.WaitHours, docs.WorkMinutes, docs.Cost, docs.Stray, docs.StrayIssues));
        Assert.Equal((1, 1, 1, 0, 1, 0), (docs.Coded, docs.Verified, docs.Tests, docs.TestsDone, docs.Settled, docs.Agreed));
        Assert.Equal((0, 0, null, null, null), AgentComparison.Sum(AgentWorkflow.EightId, [quiet, busy]) is var none ? (none.Issues, none.Timed, none.WaitHours, none.Repeats, none.Questions) : default);
    }

    [Fact]
    public void Sessions_in_Claude_Code_count_from_a_message_to_the_end_of_the_answer()
    {
        var id = 0;
        AgentEvent Event(string kind, double at, string text = "", int session = 1, string? key = "ABC-1", int? ms = null) => new() { Id = ++id, AgentSessionId = session, IssueKey = key, At = Start.AddMinutes(at), Kind = kind, Text = text, DurationMs = ms };
        var turns = AgentComparison.TurnsOf(
        [
            Event(AgentKinds.Prompt, 0, "1,2,3"), Event(AgentKinds.Prompt, 1, "", session: 2, key: null), Event(AgentKinds.Ask, 2, ms: 60000), Event(AgentKinds.Stop, 10), Event(AgentKinds.End, 11),
            Event(AgentKinds.Prompt, 20, "3 confirm"), Event(AgentKinds.Prompt, 30), Event(AgentKinds.Failed, 31)
        ]);
        Assert.Equal([("1,2,3", 10.0, 1.0, true), ("3 confirm", -1.0, 0.0, false), ("", 31.0, 0.0, false)], turns.Select(x => (x.Steps, x.To is { } to ? (to - Start).TotalMinutes : -1, x.Waited.TotalMinutes, x.IsDone)));
    }
}
