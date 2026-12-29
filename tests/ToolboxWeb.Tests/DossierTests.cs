using System.Diagnostics;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>The AI work screen reads the workflow's files as they are written: every sample here is made up.</summary>
public sealed class DossierReaderTests
{
    private static readonly DossierPlaces Places = new(@"D:\Work", ["edu", "web", "ems.be", "ems.fe"]);

    private const string Requirement = """
        # ABC-101 - Requirement

        ## Metadata

        - Task name: [XYZ] Mẫu in riêng cho danh sách thi
        - Jira status: In Analysis
        - Source scope: edu,web

        ## Acceptance Criteria

        | ID | Status | Expected behavior | Source |
        |---|---|---|---|
        | AC-01 | Confirmed | Nút Xuất ra đúng mẫu `E01` | Jira description |
        | **AC-02** | Inferred | Trường khác giữ nguyên | User |
        """;

    private const string Plan = """
        # ABC-101 - Analysis And Plan

        ## Implementation Preview

        - Target screen/form/popup: popup `DANH SÁCH THI`
        - Step 3 status: Blocked by Human Gate

        | Action | Repository | File/DB object | Form/Class | Method/Block | Intended change | AC | Decision dependency |
        |---|---|---|---|---|---|---|---|
        | Will change | edu | `Forms\E0802.cs` | `E0802` | `Export()` | Gọi hàm mới | AC-01 | None |
        | **Will change** | edu | `Forms\E0805.cs:120` | `E0802|Mode=1` | `Search()` | Giữ tên đợt | AC-01 | DEC-01 |
        | Conditional | Task artifact | `08-db_script_ABC-101.sql` | - | - | Script | AC-02 | DEC-02 |
        | Read-only | edu | `Common\Engine.cs` | - | - | Dùng lại | - | - |
        | No change | DB | `dbo.DM_Mau` | - | - | Không đụng | AC-02 | - |

        ## Decision Record

        - Decision Record confirmation hash: Not available.

        ### Decision Questions

        #### DEC-01 - Cách đánh STT

        - Exact question: STT chạy lại từ 1 ở mỗi nhóm?
        - Proposed/default: Chạy lại từ 1.
          Số cuối bằng số người của ca.
        - Required: Yes.
        - Evidence: File mẫu chỉ có một nhóm.

        | Status | Confirm | User response / note |
        |---|---|---|
        | Open | [ ] |  |

        #### DEC-02 - Cách đưa mẫu vào

        - Exact question: Tải lên hay script?
        - Proposed/default: Tải lên.
        - Required: No

        | Status | Confirm | User response / note |
        |---|---|---|
        | Open | [x] | Kèm hướng dẫn \| bản ngắn |

        ### Data Mapping Confirmation

        #### MAP-01 - Cột mã

        - Current source/control/model: `DM.Ma`
        - Proposed target model/field/column: ô Text
        - Create: Có

        | Status | Confirm | User response / note |
        |---|---|---|
        | Confirmed | [ ] | Giữ nguyên cột cũ |

        ## Scope Lock

        - Approved Scope Lock: None.

        ## Previous Result (Superseded)

        #### DEC-01 - Câu cũ

        | Status | Confirm | User response / note |
        |---|---|---|
        | Confirmed | [x] | |
        """;

    private const string Log = """
        # ABC-101 - Execution Log

        ## Source Scope

        - Source scope: `edu`,web (command 2026-01-02)

        ## Workflow Status

        | Step | Status | Completed at | Result |
        |---|---|---|---|
        | 0 - Workspace | Reused compact | 2026-01-02 | |
        | 1 - Intake | Done (rerun) | 2026-01-02 09:00 | 2 AC |
        | 2 - Impact analysis | **Completed** | 2026-01-02 09:10 | |
        | 3 - Planning and Scope Lock | Blocked by Human Gate | 2026-01-02 09:20 | Chờ DEC-01 |
        | 4 - Implementation | Pending approval | | |
        | 5 - Verification and handover | Pending | | |

        ## Scope And Changes

        - Actual changed files (`D:\Work\edu`, chưa commit):
          - `D:\Work\edu\Forms\E0802.cs` (+3/-1): sửa hàm xuất
          - `web/App/Index.cshtml` và `08-db_script_ABC-101.sql`
        - Scope drift: None.

        ## Commands And Verification

        | Stage | Command | Exit code | Status | Notes |
        |---|---|---|---|---|
        | Step 1 | GET issue | 0 | Passed | |
        | Step 4 | `msbuild a.sln` | 1 | **Failed** | CS0103 |
        """;

    private const string Tests = """
        # ABC-101 - Test Cases

        ## AC Coverage

        | AC | Test cases |
        |---|---|
        | AC-01 | TC-01, TC-02 |

        ## Test Cases

        | ID | AC | Priority | Executor | Preparation/Data | Steps | Expected | Status | Evidence |
        |---|---|---|---|---|---|---|---|---|
        | TC-01 | AC-01 | High | User | Có dữ liệu | `E0802|Mode=1` → Xuất | Đúng mẫu | Suggested/Not run | |
        | TC-02 | AC-01 | High | Agent | - | Chạy build | Mã thoát 0 | Passed (compile) | log |
        | TC-03 | AC-02 | Low | Agent/User | - | Trường khác | Như cũ | **Failed** (môi trường) | |
        """;

    private static Dossier Read(string? requirement = Requirement, string? plan = Plan, string? log = Log, string? tests = Tests) => DossierReader.Read("ABC-101", new DossierFiles(requirement, plan, log, tests), Places);

    [Fact]
    public void The_head_comes_from_the_requirement_and_the_log()
    {
        var d = Read();
        Assert.Equal("[XYZ] Mẫu in riêng cho danh sách thi", d.Title);
        Assert.Equal(["edu", "web"], d.Sources);
        Assert.Equal("popup `DANH SÁCH THI`", d.Target);
        Assert.Equal([("AC-01", "Confirmed", "Nút Xuất ra đúng mẫu `E01`"), ("AC-02", "Inferred", "Trường khác giữ nguyên")], d.Criteria.Select(x => (x.Id, x.Status, x.Text)));
        Assert.Empty(d.Problems);
    }

    [Fact]
    public void Steps_are_told_by_the_words_the_log_uses()
    {
        Assert.Equal(["done", "done", "done", "blocked", "pending", "pending"], Read().Steps.Select(x => x.State));
        Assert.Equal("Done (rerun)", Read().Steps[1].Text);
    }

    [Theory]
    [InlineData("Done", "done")]
    [InlineData("Complete (SF1 rerun)", "done")]
    [InlineData("Ready for approval", "ready")]
    [InlineData("Done – Ready for approval", "ready")]
    [InlineData("Approved", "ready")]
    [InlineData("Blocked by Human Gate", "blocked")]
    [InlineData("Pending approval", "pending")]
    [InlineData("Not requested", "pending")]
    [InlineData("Not applicable", "skipped")]
    [InlineData("Previous implementation superseded", "pending")]
    [InlineData("CUM-01 Done (chờ duyệt `PrintExcel`); CUM-02..CUM-08 Pending approval", "pending")]
    [InlineData("CUM-01 Done; CUM-02, CUM-03 Done", "done")]
    [InlineData("CUM-01 Done; CUM-02 Ready for approval", "ready")]
    [InlineData("CUM-01 Done; CUM-02 Blocked", "blocked")]
    [InlineData("CUM-01 Done; CUM-02 xem lại", "unknown")]
    [InlineData("Ready for approval (CUM-01..CUM-07); Blocked (CUM-08)", "ready")]
    [InlineData("Đã triển khai phương án A", "done")]
    [InlineData("Đã triển khai một phần", "unknown")]
    [InlineData("Implementation superseded?", "unknown")]
    public void Words_of_a_step(string text, string state) => Assert.Equal(state, DossierReader.StepState(text));

    // Free lines instead of the table: a first round up to the code, then new wishes and a second round.
    private const string Lines = """
        # ABC-101 – Nhật ký

        SOURCE_SCOPE = web | ALLOWED_SOURCE_ROOTS = D:\Work\web

        ## Timeline
        - 2026-01-02 14:38:22 Step 0 Created compact | D:\Work\TASK\ABC-101 | web
        - 2026-01-02 14:38:30 Step 1 – Jira REST, 0 bình luận. UQ-01 Open.
        - 2026-01-02 14:47:41 Step 2 – Completed. UQ-01 Answered.

        ## Step 3 – Dự thảo
        - 2026-01-02 14:52:48 +07:00 Step 3 – Blocked by Human Gate. Chờ DEC-01.
        """;

    private const string FirstRound = Lines + """


        ## Step 3 confirm – 2026-01-02 15:16:20 +07:00
        - Lệnh web ABC-101 Bước 3 confirm.
        - Step 3 – Ready for approval. Approved Scope Lock: A. Bước 4 chờ duyệt.

        ~~~powershell
        Step 5 – Done
        ~~~

        ## Bước 4 – ABC-101 · 2026-01-02 15:55:02 +07:00
        """;

    private static string States(Dossier d) => string.Join(' ', Enumerable.Range(0, 6).Select(d.StateOf));

    [Fact]
    public void Without_the_table_the_steps_come_from_the_lines()
    {
        var d = Read(requirement: "# ABC-101", log: Lines);
        Assert.Equal("done unknown done blocked pending pending", States(d));
        Assert.Equal(("Blocked by Human Gate", "2026-01-02 14:52:48 +07:00", "Chờ DEC-01."), (d.Steps[3].Text, d.Steps[3].CompletedAt, d.Steps[3].Result));
        Assert.Equal(["web"], d.Sources);
        // Said to the person, who should check; Toolkit does not go on by itself with it.
        Assert.Equal(["stepLines", "stepWords"], d.Problems);
        Assert.Null(AgentWorkflow.Docs.Next(d, "1,2"));
    }

    [Fact]
    public void The_last_word_on_a_step_counts_and_a_new_round_starts_the_later_ones_again()
    {
        Assert.Equal("done unknown done ready pending pending", States(Read(log: FirstRound)));
        var coded = FirstRound + "\n- Giữ nguyên Decision Record. Bước 4 đã triển khai phương án A. Chưa thực hiện Bước 5.\n";
        Assert.Equal("done unknown done ready done pending", States(Read(log: coded)));
        var again = coded + "\n## R2 · 2026-01-03\n- Bước 2 R2 Completed. Thêm SP.\n- 2026-01-03 23:41:59 +07:00 Bước 3 R2 – Blocked by Human Gate. DEC-03.\n";
        Assert.Equal("done unknown done blocked pending pending", States(Read(log: again)));
        Assert.Equal("done unknown done ready pending pending", States(Read(log: again + "- Step 3 – Ready for approval. Selected option: C.\n")));
    }

    [Fact]
    public void A_step_only_named_is_not_clear_and_orders_say_nothing()
    {
        Assert.Equal("unknown", Read(log: Lines + "\n- Step 3 – Ready for approval.\n\n## Bước 4 – bắt đầu\n").StateOf(4));
        Assert.Equal(["noSteps"], Read(log: "# ABC-101\n\n- Bước 1,2,3 xong\n- Step 3-5 Done\n- Step 12 Done\n- Step 3 – Approved Scope Lock: None\n").Problems.Take(1));
    }

    [Fact]
    public void Decisions_carry_the_question_the_proposal_and_the_answer_with_its_line()
    {
        var d = Read();
        Assert.Equal(["DEC-01", "DEC-02", "MAP-01"], d.Decisions.Select(x => x.Id));

        var first = d.Decisions[0];
        Assert.Equal(("Cách đánh STT", "STT chạy lại từ 1 ở mỗi nhóm?", "Chạy lại từ 1.\nSố cuối bằng số người của ca.", true), (first.Topic, first.Question, first.Proposal, first.Required));
        Assert.Equal(("Open", false, "", false, false), (first.Status, first.Ticked, first.Note, first.IsAnswered, first.IsSettled));
        Assert.Equal("| Open | [ ] |  |", Plan.ReplaceLineEndings("\n").Split('\n')[first.Line - 1]);

        // Answered, but the AI has not taken it over: Bước 3 confirm comes next.
        var second = d.Decisions[1];
        Assert.Equal((true, "Kèm hướng dẫn | bản ngắn", true, false, false), (second.Ticked, second.Note, second.IsAnswered, second.IsSettled, second.Required));

        var mapping = d.Decisions[2];
        Assert.Equal(("ô Text", true), (mapping.Proposal, mapping.IsSettled));
        Assert.Equal(["Current source/control/model", "Create"], mapping.More.Select(x => x.Name));
    }

    [Fact]
    public void A_block_of_the_template_nobody_filled_in_is_no_question()
    {
        const string rows = "| Status | Confirm | User response / note |\n|---|---|---|\n| Open | [ ] |  |\n\n";
        var plan = $"## Decision Record\n\n#### DEC-01 - <Topic>\n\n- Exact question:\n- Proposed/default:\n\n{rows}#### DEC-02 - List<string> or array\n\n- Current/proposed: a list.\n\n{rows}";
        var decision = Assert.Single(DossierReader.Read("ABC-1", new DossierFiles(null, plan, null, null), Places).Decisions);
        Assert.Equal(("DEC-02", "List<string> or array", "a list."), (decision.Id, decision.Topic, decision.Proposal));
    }

    [Fact]
    public void An_answer_row_that_cannot_be_read_is_said_not_guessed()
    {
        var d = Read(plan: Plan.Replace("| Open | [ ] |  |", "| Chờ | ? |  |"));
        Assert.Equal((0, "", false), (d.Decisions[0].Line, d.Decisions[0].Status, d.Decisions[0].IsAnswered));
        Assert.Contains("decision", d.Problems);
    }

    [Fact]
    public void Files_without_a_log_or_with_unknown_words_are_marked()
    {
        Assert.Equal(["noLog"], Read(log: null).Problems);
        Assert.Equal(["noSteps"], Read(log: "# ABC-101").Problems);
        Assert.Equal(["stepWords"], Read(log: Log.Replace("Pending approval", "Đang chờ")).Problems);
        Assert.Equal("ABC-101", DossierReader.Read("ABC-101", new DossierFiles(null, null, null, null), Places).Key);
    }

    [Fact]
    public void The_preview_names_files_scripts_and_database_objects()
    {
        var d = Read();
        Assert.Equal(["will", "will", "conditional", "read", "none"], d.Preview.Select(x => x.Action));
        // The pipe inside `code` belongs to the text.
        Assert.Equal(("`E0802|Mode=1`", "`Search()`"), (d.Preview[1].Form, d.Preview[1].Block));
        Assert.Equal([new DossierPath("edu", @"Forms\E0805.cs", "file")], d.Preview[1].Paths);
        Assert.Equal([new DossierPath("", "08-db_script_ABC-101.sql", "script")], d.Preview[2].Paths);
        Assert.Equal([new DossierPath("", "dbo.DM_Mau", "db")], d.Preview[4].Paths);

        // No Scope Lock yet: what the preview will change stands in for it.
        Assert.False(d.IsLocked);
        Assert.Equal([@"Forms\E0802.cs", @"Forms\E0805.cs"], d.Scope.Select(x => x.Path));
    }

    [Fact]
    public void A_scope_lock_counts_once_the_answers_were_taken_over()
    {
        const string table = """
            ## Scope Lock

            ### Allowed Changes

            | Repository path | Symbol/function/DB object | Intended change |
            |---|---|---|
            | `D:\Work\edu\Forms\E0802.cs` | `Export()` | Gọi hàm mới |
            | `web/App/Index.cshtml` | - | Nút |

            ### Allowed New Files

            - `web\App\New.cs`: lớp mới

            ### Out Of Scope

            - `edu\Common\Engine.cs`
            """;
        var locked = Plan.ReplaceLineEndings("\n").Replace("## Scope Lock\n\n- Approved Scope Lock: None.", table.ReplaceLineEndings("\n"));
        var approved = Log.Replace("Blocked by Human Gate", "Ready for approval").Replace("- Scope drift: None.", "- Decision Record confirmation hash: `" + new string('a', 64) + "`");
        Assert.Contains("Allowed New Files", locked);

        var d = Read(plan: locked, log: approved);
        Assert.True(d.IsLocked);
        Assert.Equal([new("edu", @"Forms\E0802.cs", "file"), new("web", @"App\Index.cshtml", "file"), new DossierPath("web", @"App\New.cs", "file")], d.Scope);
        Assert.False(Read(plan: locked).IsLocked);
    }

    [Fact]
    public void Work_in_parts_keeps_its_decisions_and_replaced_ones_do_not_count()
    {
        const string row = "| Status | Confirm | User response / note |\n|---|---|---|\n| Open | [ ] | |\n";
        var plan = $"## Decision Record\n\n#### DEC-01 - Một\n\n{row}\n## CUM-2\n\n### Decision Record - CUM-2\n\n#### DEC-02 - Hai\n\n{row}\n## Previous Decision Record (Superseded 2026-01-01)\n\n#### DEC-09 - Cũ\n\n{row}";
        Assert.Equal(["DEC-01", "DEC-02"], Read(plan: plan).Decisions.Select(x => x.Id));
    }

    [Fact]
    public void Rows_after_a_note_still_belong_to_their_table()
    {
        var text = Tests.ReplaceLineEndings("\n") + "\n\n### Vòng 2\n\n| TC-04 | AC-02 | Low | User | - | Mở lại | Như cũ | Passed | |\n";
        Assert.Equal(["TC-01", "TC-02", "TC-03", "TC-04"], Read(tests: text).Tests.Select(x => x.Id));
    }

    [Fact]
    public void Vietnamese_headings_are_known()
    {
        var log = Log.Replace("## Source Scope", "## Phạm vi source").Replace("## Scope And Changes", "## Phạm vi và thay đổi");
        Assert.Equal(3, Read(log: log).Changed.Count);
        var tests = Tests.Replace("| ID | AC | Priority | Executor | Preparation/Data | Steps | Expected | Status | Evidence |", "| Mã | AC | Ưu tiên | Người thực hiện | Chuẩn bị/dữ liệu | Thao tác | Kết quả mong đợi | Trạng thái | Bằng chứng |");
        Assert.Equal([("user", "none"), ("agent", "passed"), ("user", "failed")], Read(tests: tests).Tests.Select(x => (x.Who, x.State)));
    }

    [Fact]
    public void Changed_files_and_commands_come_from_the_log()
    {
        var d = Read();
        Assert.Equal([new("edu", @"Forms\E0802.cs", "file"), new("web", @"App\Index.cshtml", "file"), new DossierPath("", "08-db_script_ABC-101.sql", "script")], d.Changed);
        Assert.Equal([("passed", "0"), ("failed", "1")], d.Commands.Select(x => (x.State, x.ExitCode)));
    }

    [Fact]
    public void Tests_know_who_runs_them_and_where_they_stand()
    {
        var d = Read();
        Assert.Equal([("TC-01", "user", "none"), ("TC-02", "agent", "passed"), ("TC-03", "user", "failed")], d.Tests.Select(x => (x.Id, x.Who, x.State)));
        Assert.Equal(("`E0802|Mode=1` → Xuất", "Đúng mẫu"), (d.Tests[0].Steps, d.Tests[0].Expected));
        Assert.StartsWith("| TC-01 |", Tests.ReplaceLineEndings("\n").Split('\n')[d.Tests[0].Line - 1]);
    }

    [Theory]
    [InlineData(@"..\secret.txt")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData(@"\\server\share\a.cs")]
    [InlineData("Export()")]
    [InlineData("git status")]
    public void Texts_that_are_no_path_in_the_workspace_name_no_file(string text) => Assert.Empty(DossierReader.Paths("`" + text + "`", Places, "edu"));
}

public sealed class AgentWorkspaceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-work-").FullName;
    private readonly AgentWorkspace _workspace = new();

    public AgentWorkspaceTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "edu", ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "notes"));
        Issue(@"issues\ABC\ABC-1", "Done");
        Issue("ABC-2", "Pending");
        Issue("ISSUE-001", "Pending");
        Directory.CreateDirectory(Path.Combine(_root, "TASK", "ABC-3"));
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal); // git writes its objects read-only
        }

        Directory.Delete(_root, recursive: true);
    }

    private void Issue(string folder, string step5) => Write(Path.Combine("TASK", folder, "03-execution-log.md"),
        $"- Source scope: edu\n\n| Step | Status | Completed at | Result |\n|---|---|---|---|\n| 1 - Intake | Done | | |\n| 2 - Impact | Done | | |\n| 5 - Verification | {step5} | | |\n");

    private string Write(string path, string text)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    [Fact]
    public void Issues_stand_under_TASK_or_under_their_project()
    {
        var content = _workspace.Read(_root);
        Assert.Equal(["ABC-1", "ABC-2"], content.Entries.Select(x => x.Dossier.Key));
        Assert.Equal(1, content.Skipped); // ABC-3 has none of the files
        Assert.Equal(["edu"], AgentWorkspace.PlacesOf(_root).Repos);
    }

    [Fact]
    public void The_stamp_changes_with_a_file_and_only_then()
    {
        var first = _workspace.Read(_root);
        Assert.Equal(first.Stamp, _workspace.Read(_root).Stamp);
        Assert.Same(first.Entries[0].Dossier, _workspace.Read(_root).Entries[0].Dossier);

        Issue("ABC-2", "Done - later");
        var second = _workspace.Read(_root);
        Assert.NotEqual(first.Stamp, second.Stamp);
        Assert.Equal("done", second.Entries[1].Dossier.StateOf(5));
    }

    [Fact]
    public void An_issue_in_two_places_is_shown_once_and_marked()
    {
        Issue(@"issues\ABC\ABC-2", "Done");
        var entry = Assert.Single(_workspace.Read(_root).Entries, x => x.Dossier.Key == "ABC-2");
        Assert.Contains("twoFolders", entry.Dossier.Problems);
        Assert.EndsWith(@"TASK\ABC-2", entry.Folder);
    }

    [Fact]
    public void The_check_names_what_is_missing()
    {
        Write(@"TASK\prompts\01-intake.md", "x");
        var items = _workspace.Check(_root).ToDictionary(x => x.Name);
        Assert.Equal(("missing", "part", "part", "missing", "ok", "ok"), (items["agents"].State, items["prompts"].State, items["template"].State, items["eight"].State, items["issues"].State, items["repos"].State));
        Assert.Equal(5, items["prompts"].Names.Count);
        Assert.Equal(["edu"], items["repos"].Names);
    }

    [Fact]
    public void The_check_says_why_an_issue_is_not_read_in_full()
    {
        Issue("ABC-2", "Đang chờ");
        var issues = _workspace.Check(_root).Single(x => x.Name == "issues");
        Assert.Equal(("part", 2), (issues.State, issues.Count));
        var unread = Assert.Single(issues.Unread!);
        Assert.Equal(("ABC-2", "stepWords"), (unread.Key, Assert.Single(unread.Problems)));
        Assert.Equal(new UnreadStep(5, "Đang chờ"), Assert.Single(unread.Steps));
    }

    [Fact]
    public void A_picked_folder_is_the_one_around_TASK()
    {
        Assert.Equal(_root, AgentWorkspace.Normalize(_root + "\\"));
        Assert.Equal(_root, AgentWorkspace.Normalize($"\"{Path.Combine(_root, "TASK")}\""));
        Assert.Null(AgentWorkspace.Normalize(Path.GetPathRoot(_root)));
        Assert.Null(AgentWorkspace.Normalize(@"TASK"));
        Assert.Null(AgentWorkspace.Normalize(Path.Combine(_root, "none")));
    }

    [Fact]
    public async Task Git_shows_open_changes_new_files_and_commits_of_the_issue_and_leaves_the_repository_alone()
    {
        var repo = Path.Combine(_root, "web");
        Directory.CreateDirectory(repo);
        Git(repo, "init -q -b main");
        Write(@"web\App\Một.cs", "một\nhai\nba\n");
        Write(@"web\App\Other.cs", "other\n");
        Git(repo, "add .");
        Git(repo, "commit -q -m \"[ABC-12] Thêm file\"");
        Write(@"web\App\Other.cs", "other\nof ABC-1\n");
        Git(repo, "commit -q -a -m \"ABC-1: sửa Other\"");
        Git(repo, "checkout -q -b part HEAD~1");
        Write(@"web\App\Part.cs", "part\n");
        Git(repo, "add .");
        Git(repo, "commit -q -m \"ABC-7: việc khác\"");
        Git(repo, "checkout -q main");
        Git(repo, "merge -q --no-ff part -m \"Merge part: ABC-1, ABC-7\"");
        Write(@"web\App\Một.cs", "một\nhai sửa\nba\n");
        Write(@"web\App\New.cs", "mới\n");
        Write(@"web\App\Other.cs", "changed by another issue\n");
        var index = File.GetLastWriteTimeUtc(Path.Combine(repo, ".git", "index"));

        var changes = await new GitReader().ReadAsync(repo, [@"App\Một.cs", @"App\New.cs", @"App\Gone.cs"], "ABC-1", default);

        Assert.Equal("main", changes.Branch);
        Assert.Equal([("App/Một.cs", "changed", 1, 1), ("App/New.cs", "added", 1, 0)], changes.Files.Select(x => (x.Path, x.Change, x.Added, x.Removed)));
        Assert.Equal(["@", " ", "-", "+", " "], changes.Files[0].Lines.Select(x => x.Kind));
        // ABC-12 is another issue, and a merge that names this one brings the work of others.
        var commit = Assert.Single(changes.Commits);
        Assert.Equal(("ABC-1: sửa Other", "App/Other.cs"), (commit.Subject, Assert.Single(commit.Files).Path));
        Assert.Equal(index, File.GetLastWriteTimeUtc(Path.Combine(repo, ".git", "index")));

        Assert.Null((await new GitReader().ReadAsync(Path.Combine(_root, "notes"), [], "ABC-1", default)).Branch);
    }

    private static void Git(string folder, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", "-c user.name=Test -c user.email=test@example.com -c core.autocrlf=false " + arguments) { WorkingDirectory = folder, CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
