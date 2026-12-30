using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>
/// The workflows (docs/AI_WORK_PLAN.md, section 14): their commands, what the AI goes on with by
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
        Assert.Equal(@"Làm theo TASK\prompts-6-buoc: ABC-1, repo edu,web, bước 2", AgentWorkflow.Six.Command(["edu", "web"], "ABC-1", "2"));
        Assert.Equal(@"Làm theo TASK\prompts-6-buoc: ABC-1, bước 2 hỏi lại", AgentWorkflow.Six.Command([], "ABC-1", "2 ask"));
        Assert.Equal(@"Làm theo TASK\prompts-3-buoc: ABC-1, bước 2b approve", AgentWorkflow.Three.Command([], "ABC-1", AgentWorkflow.Three.Approve));
        Assert.All(AgentWorkflow.All, x => Assert.True(x.Allows(x.Approve) && x.Allows(x.Confirm) && x.StepOf(x.Approve) == x.Code));
        // Code never without the approval, and one step at a time.
        Assert.All(new[] { "4", "7", "5 approve", "3 confirm", "1,2", "2a", "" }, x => Assert.False(AgentWorkflow.Six.Allows(x), x));
        Assert.All(new[] { "2", "2b", "2c", "4", "2a approve", "1,2a", "" }, x => Assert.False(AgentWorkflow.Three.Allows(x), x));
        Assert.All(new[] { "4", "6", "8", "5 approve", "3,4", "2 ask", "" }, x => Assert.False(AgentWorkflow.Docs.Allows(x), x));
        Assert.Equal((2, 3, 4, 0), (AgentWorkflow.Three.StepOf("2a ask"), AgentWorkflow.Three.StepOf("2b approve"), AgentWorkflow.Three.StepOf("3"), AgentWorkflow.Three.StepOf("2")));
    }

    [Theory]
    [InlineData(@"Làm theo TASK\prompts-6-buoc: ABC-1, repo edu,web, bước 2", "ABC-1", "2")]
    [InlineData(@"làm theo TASK/prompts-6-buoc/README.md: abc-1, bước 4 approve", "ABC-1", "4 approve")]
    [InlineData("Làm theo `TASK\\prompts-3-buoc`: ABC-1, repo asc.ems.be , bước 2a hỏi lại\n\nNgười dùng hỏi lại:\nXYZ-9 làm khác", "ABC-1", "2a ask")]
    [InlineData("edu ABC-1 Bước 3 confirm", "ABC-1", "3 confirm")]
    public void A_session_is_known_by_the_command_of_any_workflow(string prompt, string key, string steps) =>
        Assert.Equal(new AgentCommand(key, steps, true), AgentSignalReader.CommandOf(prompt.Normalize(), _ => true));

    [Fact]
    public void The_command_Toolkit_sends_is_the_one_it_recognizes()
    {
        foreach (var flow in AgentWorkflow.All)
        {
            foreach (var order in new[] { "1", "2 ask", "2a", "2a ask", "3", "5", "6", flow.Confirm, flow.Approve }.Where(flow.Allows))
            {
                Assert.Equal(new AgentCommand("ABC-1", order, true), AgentSignalReader.CommandOf(flow.Command(["edu", "asc.ems.be"], "ABC-1", order), _ => false));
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
    public void A_batch_goes_on_until_the_person_is_needed_or_its_end()
    {
        string? Next(AgentWorkflow flow, string states, string order, int target = 9, DossierTest? test = null) => flow.Next(Issue(flow, states, test: test), order, target);
        Assert.Equal("2", Next(AgentWorkflow.Docs, "ddpppp", "1"));
        Assert.Equal("3", Next(AgentWorkflow.Docs, "dddppp", "2"));
        Assert.Null(Next(AgentWorkflow.Docs, "dddrpp", "3"));
        Assert.Equal("5", Next(AgentWorkflow.Docs, "dddrdp", "4 approve"));
        Assert.Null(Next(AgentWorkflow.Docs, "dddrdd", "5"));
        // Not done as told, stopped, or as far as it was to go.
        Assert.Null(Next(AgentWorkflow.Docs, "dppppp", "1"));
        Assert.Null(Next(AgentWorkflow.Docs, "ddbppp", "2"));
        Assert.Null(Next(AgentWorkflow.Docs, "ddpppp", "1", target: 1));
        Assert.Equal("2", Next(AgentWorkflow.Docs, "ddpppp", "1", target: 2));

        Assert.Equal("3", Next(AgentWorkflow.Six, "pddpppp", "2"));
        Assert.Null(Next(AgentWorkflow.Six, "pdbpppp", "2"));
        Assert.Null(Next(AgentWorkflow.Six, "pddpppp", "2 ask"));
        // The approval is always the person's.
        Assert.Null(Next(AgentWorkflow.Six, "pddrppp", "3"));
        Assert.Null(Next(AgentWorkflow.Six, "pdddppp", "3"));
        Assert.Equal("5", Next(AgentWorkflow.Six, "pddrdpp", "4 approve"));
        Assert.Null(Next(AgentWorkflow.Six, "pddrddp", "5", test: Test(DossierStates.NotRun)));
        Assert.Null(Next(AgentWorkflow.Six, "pddrddp", "5"));
        Assert.Null(Next(AgentWorkflow.Six, "pddrddp", "5", test: Test(DossierStates.Failed)));
        Assert.Equal("6", Next(AgentWorkflow.Six, "pddrddp", "5", test: Test(DossierStates.Passed)));

        Assert.Equal("2a", Next(AgentWorkflow.Three, "pdppp", "1"));
        // It waits for the results of a script.
        Assert.Null(Next(AgentWorkflow.Three, "pdbpp", "2a"));
        Assert.Null(Next(AgentWorkflow.Three, "pdrdp", "2b approve", test: Test(DossierStates.NotRun)));
        Assert.Equal("3", Next(AgentWorkflow.Three, "pdrdp", "2b approve", test: Test(DossierStates.Passed)));
    }

    [Fact]
    public void A_batch_ends_where_it_was_to_go()
    {
        Assert.True(AgentWorkflow.Six.Reached(Issue(AgentWorkflow.Six, "pddrppp"), 3), "planned, waits for the approval");
        Assert.True(AgentWorkflow.Six.Reached(Issue(AgentWorkflow.Six, "pddpppp"), 2));
        Assert.False(AgentWorkflow.Six.Reached(Issue(AgentWorkflow.Six, "pdbpppp"), 2));
        Assert.False(AgentWorkflow.Six.Reached(Issue(AgentWorkflow.Six, "pddrppp"), 5));
    }

    [Fact]
    public void Nothing_goes_on_over_a_failure_or_an_open_question()
    {
        Assert.Null(AgentWorkflow.Docs.Next(Issue(AgentWorkflow.Docs, "dddrdp", command: DossierStates.Failed), "4 approve", 9));
        Assert.Null(AgentWorkflow.Six.Next(Issue(AgentWorkflow.Six, "pddpppp", Decision("Open")), "2", 9));
        // Answered, but nobody took the answer over yet.
        Assert.Null(AgentWorkflow.Six.Next(Issue(AgentWorkflow.Six, "pddpppp", Decision("Open", ticked: true)), "2", 9));
        Assert.Null(AgentWorkflow.Docs.Next(Issue(AgentWorkflow.Docs, "ddpppp") with { Problems = ["stepWords"] }, "1", 9));
        // Every order it names may be started, and none of them writes code.
        const string letters = "drbp";
        foreach (var flow in AgentWorkflow.All)
        {
            foreach (var order in new[] { "1", "2", "2a", "3", "5", "6", flow.Approve }.Where(flow.Allows))
            {
                for (var n = 0; n < 4096; n++)
                {
                    var states = "p" + string.Concat(Enumerable.Range(0, 6).Select(x => letters[(n >> (2 * x)) & 3]));
                    if (flow.Next(Issue(flow, states), order, 9) is { } next)
                    {
                        Assert.True(flow.Allows(next) && next != flow.Approve, $"{flow.Id} {states} {order} → {next}");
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

        Assert.All(AgentTemplates.Create(_root, ["six", "roles"]), x => Assert.True(x.StartsWith(@"TASK\prompts-6-buoc\") || x.StartsWith(@"TASK\vai-tro\"), x));
        Assert.Equal([AgentWorkflow.SixId], AgentWorkspace.WorkflowsOf(_root));
        Assert.False(File.Exists(Path.Combine(_root, "TASK", "prompts", "02-impact-analysis.md")));

        AgentTemplates.Create(_root, ["agents", "prompts", "template"]);
        AgentTemplates.Create(_root, ["three"]);
        Assert.Equal([AgentWorkflow.DocsId, AgentWorkflow.SixId, AgentWorkflow.ThreeId], AgentWorkspace.WorkflowsOf(_root));
        Assert.Equal(("my own rules", "my own step"), (File.ReadAllText(Path.Combine(_root, "AGENTS.md")), File.ReadAllText(Path.Combine(_root, "TASK", "prompts", "01-intake.md"))));
        Assert.Empty(AgentTemplates.Missing(_root));
        Assert.Empty(AgentTemplates.Create(_root, ["agents", "prompts", "template", "six", "three", "roles"]));

        var made = File.ReadAllBytes(Path.Combine(_root, "TASK", "prompts-6-buoc", "README.md"));
        Assert.Equal([0xEF, 0xBB, 0xBF], made[..3]);
        Assert.Equal(made.Count(x => x == '\n'), made.Zip(made.Skip(1)).Count(x => x is { First: (byte)'\r', Second: (byte)'\n' }));
        Assert.True(new AgentWorkspace().Check(_root).Where(x => x.Name != "repos").All(x => x.State == "ok"), "a new folder can be used at once");
    }

    [Fact]
    public void The_templates_name_no_folder_of_a_computer_and_every_file_of_the_steps()
    {
        Assert.Equal(["agents", "prompts", "roles", "six", "template", "three"], AgentTemplates.All.Select(x => x.Group).Distinct().Order());
        Assert.All(AgentTemplates.All, x => Assert.DoesNotMatch(@"[A-Za-z]:\\|ASC|DbConnection", x.Text));
        foreach (var flow in new[] { AgentWorkflow.Six, AgentWorkflow.Three })
        {
            var own = AgentTemplates.All.Where(x => x.Path.StartsWith($@"TASK\{flow.Folder}\", StringComparison.Ordinal)).ToList();
            var readme = own.Single(x => x.Path.EndsWith(@"\README.md", StringComparison.Ordinal)).Text;
            var steps = own.Select(x => Path.GetFileName(x.Path)).Where(x => char.IsAsciiDigit(x[0]) && !x.StartsWith('0')).ToList();
            Assert.Equal(flow.Labels, steps.Select(x => x.Split('-')[0]).Order(StringComparer.Ordinal));
            Assert.All(steps, x => Assert.Contains($"`{x}`", readme));
            // The sentences it teaches are the ones Toolkit sends.
            Assert.Contains(flow.Command([flow == AgentWorkflow.Six ? "app,web" : "app"], "ABC-101", flow.Approve), readme);
        }

        // Every role there is has its file, and the prompts name no other.
        Assert.Equal(AgentRoles.All.Select(x => x.Name).Order(), AgentTemplates.All.Where(x => x.Group == "roles").Select(x => Path.GetFileNameWithoutExtension(x.Path)).Order());
    }

    [Fact]
    public void A_step_gets_the_roles_it_works_with_and_only_one_of_them_writes_source()
    {
        string[] Of(AgentWorkflow flow, string order) => AgentRoles.Json(_root, flow, order) is { } json ? System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject().Select(x => x.Key).ToArray() : [];
        Assert.Empty(Of(AgentWorkflow.Docs, "4 approve"));
        Assert.Empty(Of(AgentWorkflow.Six, "1"));
        Assert.Equal(["khao-sat"], Of(AgentWorkflow.Six, "2"));
        Assert.Equal(["dev", "du-lieu"], Of(AgentWorkflow.Six, "4 approve"));
        Assert.Equal(["qa"], Of(AgentWorkflow.Six, "5"));
        Assert.Equal(["khao-sat", "du-lieu"], Of(AgentWorkflow.Three, "2a"));
        // The person's own text of a role counts.
        Directory.CreateDirectory(Path.Combine(_root, "TASK", "vai-tro"));
        File.WriteAllText(Path.Combine(_root, "TASK", "vai-tro", "qa.md"), "my own QA");
        var qa = System.Text.Json.Nodes.JsonNode.Parse(AgentRoles.Json(_root, AgentWorkflow.Six, "5")!)!["qa"]!;
        Assert.Equal("my own QA", qa["prompt"]!.ToString());
        Assert.Contains("Write", qa["disallowedTools"]!.AsArray().Select(x => x!.ToString()));
        Assert.False(qa["background"]!.GetValue<bool>());
    }

    [Fact]
    public void An_issue_begins_with_the_files_of_its_workflow_and_keeps_those_it_has()
    {
        var folder = Path.Combine(_root, "TASK", "issues", "ABC", "ABC-1");
        AgentTemplates.StartIssue(_root, folder, AgentWorkflow.Docs, "ABC-1", ["app"]);
        Assert.False(Directory.Exists(folder));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "01-requirement.md"), "mine");
        AgentTemplates.StartIssue(_root, folder, AgentWorkflow.Three, "ABC-1", ["app", "web"]);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "01-requirement.md")));
        var d = Assert.Single(new AgentWorkspace().Read(_root).Entries).Dossier;
        Assert.Equal(AgentWorkflow.ThreeId, d.Workflow);
        Assert.Equal(["app", "web"], d.Sources);
        Assert.Equal([1, 2, 3, 4], d.Steps.Select(x => x.Number));
        Assert.DoesNotContain("{{", File.ReadAllText(Path.Combine(folder, "03-execution-log.md")));
    }

    [Theory]
    [InlineData("SELECT TOP 100 * FROM dbo.HocPhi -- DELETE later", "")]
    [InlineData("SELECT * INTO #t FROM dbo.A; INSERT INTO #t SELECT 1; UPDATE #t SET a = 'UPDATE x'; DROP TABLE #t; CREATE TABLE #u (a int)", "")]
    [InlineData("DECLARE @t TABLE (a int); INSERT @t VALUES (1); DELETE FROM @t", "")]
    [InlineData("update dbo.A set b = 1; EXEC dbo.Fix", "UPDATE,EXEC")]
    [InlineData("SELECT * INTO dbo.Copy FROM dbo.A", "INTO")]
    [InlineData("DELETE dbo.A; TRUNCATE TABLE dbo.B; ALTER TABLE dbo.C ADD d int; DROP PROCEDURE dbo.D; MERGE dbo.E AS t", "DELETE,TRUNCATE,ALTER,DROP,MERGE")]
    public void A_script_that_should_only_look_says_when_it_writes(string sql, string words) => Assert.Equal(words, string.Join(',', SqlScriptCheck.Writes(sql)));

    [Fact]
    public void Proposed_subtasks_are_read_with_their_hours()
    {
        var file = "# ABC-1\n\n| Title | Work | Points | Hours | Reason |\n|---|---|---|---|---|\n| Sửa mẫu in | Đúng `E01` | 2 | 4 | như ABC-9 |\n| Sửa API | x | 5 | 9,5h | lớn |\n| <tiêu đề> | | | | |\n| Rà lại | | | ? | |\n";
        var d = DossierReader.Read("ABC-1", new DossierFiles(null, null, null, null, file), new DossierPlaces(@"C:\work", []));
        Assert.Equal([("Sửa mẫu in", 2, 4m), ("Sửa API", 5, 9.5m), ("Rà lại", null, null)], d.Proposed.Select(x => (x.Title, x.Points, x.Hours)));
    }

    private static string Template(string path) => AgentTemplates.All.Single(x => x.Path == path).Text.Replace("{{KEY}}", "ABC-1").Replace("\r\n", "\n");

    private static Dossier Read(string plan, string log, string? tests = null) =>
        DossierReader.Read("ABC-1", new DossierFiles(Template(@"TASK\prompts-6-buoc\mau\01-requirement.md"), plan, log, tests), new DossierPlaces(@"C:\work", ["app", "web"]));

    [Fact]
    public void An_issue_of_the_six_steps_is_read_from_its_own_template()
    {
        var plan = Template(@"TASK\prompts-6-buoc\mau\02-analysis-and-plan.md");
        var log = Template(@"TASK\prompts-6-buoc\mau\03-execution-log.md");
        var empty = Read(plan, log);
        Assert.Equal((AgentWorkflow.SixId, 0, 0, false), (empty.Workflow, empty.Decisions.Count, empty.Scope.Count, empty.IsLocked));
        Assert.Empty(empty.Problems);
        Assert.Equal([1, 2, 3, 4, 5, 6], empty.Steps.Select(x => x.Number));
        Assert.All(empty.Steps, x => Assert.Equal(DossierStates.Pending, x.State));

        // The block of 2-phan-tich.md and the rows of 3-chot-huong.md, filled in.
        var asked = plan.Replace("- Not evaluated.", "#### DEC-01 - STT\n\n- Exact question: Chạy lại từ 1?\n- Proposed/default: Có.\n- Required: Yes.\n- Evidence: Mẫu.\n\n| Status | Confirm | User response / note |\n|---|---|---|\n| Open | [ ] |  |");
        var waiting = Read(asked, log.Replace("| 2 - Analysis and questions | Pending", "| 2 - Analysis and questions | Blocked"));
        Assert.Equal((1, "Chạy lại từ 1?", false), (waiting.Decisions.Count, waiting.Decisions[0].Question, waiting.Decisions[0].IsAnswered));

        var ready = log.Replace("| 3 - Direction | Pending", "| 3 - Direction | Ready for approval");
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
        var entry = new DossierEntry("x", Start, Start, 0, Issue(AgentWorkflow.Six, "pddrdpp", Decision("Confirmed", ticked: true), test: Test(DossierStates.Passed)), new Dictionary<string, string>());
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
        Assert.Equal((0, 0, null, null, null), AgentComparison.Sum(AgentWorkflow.SixId, [quiet, busy]) is var none ? (none.Issues, none.Timed, none.WaitHours, none.Repeats, none.Questions) : default);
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
