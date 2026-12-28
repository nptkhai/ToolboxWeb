using System.Text;
using Microsoft.Extensions.Configuration;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Tests;

/// <summary>Answers and test results written into a dossier: only the person's cells change, whatever the row looks like.</summary>
public sealed class DossierWriterTests
{
    private const string Plan = """
        # Analysis

        ## Decision Record

        #### DEC-01 - Numbers

        - Exact question: Start again?
        - Proposed/default: Yes.

        | Status | Confirm | User response / note |
        |---|---|---|
        | Open | [ ] |  |

        #### DEC-02 - Empty list

        | Status | Confirm | User response / note |
        |---|---|---|
        | Proposed | [ ] | |

        #### DEC-03 - Done already

        | Status | Confirm | User response / note |
        |---|---|---|
        | Confirmed | [x] | keep |

        #### MAP-01 - Column

        | Status | Confirm | User response / note |
        |---|---|---|
        | Rejected | [ ] | Missing replacement answer |

        #### DEC-04 - No third cell

        | Status | Confirm | User response / note |
        |---|---|---|
        | Open | [] |

        ## Next

        Text `a|b` after.
        """;

    private const string Tests = """
        # Test Cases

        | ID | AC | Priority | Executor | Preparation/Data | Steps | Expected | Status | Evidence |
        |---|---|---|---|---|---|---|---|---|
        | TC-01 | AC-01 | High | User | - | Open `E01|Mode=1` | Shown | Suggested/Not run | |
        | TC-02 | AC-01 | High | User/Agent | - | Print | Paper | Passed (LocalDB) | Harness \| exit 0 |
        | TC-03 | AC-02 | Low | Agent | - | Build | 0 | Passed | |
        | TC-04 | AC-02 | Low | User | - | Mail | Sent | **Not run** | Ảnh chụp |
        | TC-05 | AC-02 | Low | User | - | Mail | Sent |

        ## Older

        | ID | Các bước | Kết quả mong đợi |
        |---|---|---|
        | TC-06 | Mở | Hiện |

        | ID | Steps | Expected | Status |
        |---|---|---|---|
        | TC-07 | Open | Shown | Not run |
        """;

    private static readonly DateTime At = new(2026, 12, 28, 14, 5, 0);

    private static DossierDecision Decision(string plan, string id) => DossierReader.Read("ABC-1", new DossierFiles(null, plan, null, null), new DossierPlaces("C:\\x", [])).Decisions.Single(x => x.Id == id);

    private static DossierTest Test(string tests, string id) => DossierReader.Read("ABC-1", new DossierFiles(null, null, null, tests), new DossierPlaces("C:\\x", [])).Tests.Single(x => x.Id == id);

    private static (string Line, DossierDecision Now) Answer(string id, bool ticked, string note, string plan = Plan)
    {
        var (text, edits) = DossierWriter.Answer(plan, [new DossierAnswer(id, Decision(plan, id).Line, ticked, note)]);
        OnlyThoseLines(plan, text, edits);
        return (edits.SingleOrDefault()?.After ?? string.Empty, Decision(text, id));
    }

    private static (string Line, DossierTest Now) Result(string id, bool passed, string note)
    {
        var (text, edits) = DossierWriter.Result(Tests, new DossierResult(id, Test(Tests, id).Line, passed, note), At);
        OnlyThoseLines(Tests, text, edits);
        return (edits.Single().After, Test(text, id));
    }

    private static void OnlyThoseLines(string before, string after, IReadOnlyList<DossierEdit> edits)
    {
        var (old, now) = (before.ReplaceLineEndings("\n").Split('\n'), after.ReplaceLineEndings("\n").Split('\n'));
        Assert.Equal(old.Length, now.Length);
        Assert.Equal(edits.Select(x => (x.Line, x.Before, x.After)), old.Zip(now).Select((x, n) => (Line: n + 1, x.First, x.Second)).Where(x => x.First != x.Second));
    }

    [Theory]
    [InlineData(true, "", "| Open | [x] |  |")]
    [InlineData(true, "and the total", "| Open | [x] | and the total |")]
    [InlineData(false, "run on", "| Open | [ ] | run on |")]
    [InlineData(false, "Không áp dụng: one group", "| Open | [ ] | Không áp dụng: one group |")]
    public void An_answer_changes_the_box_and_the_note_and_never_the_status(bool ticked, string note, string line)
    {
        var (written, now) = Answer("DEC-01", ticked, note);
        Assert.Equal(line, written);
        Assert.Equal(("Open", ticked, note), (now.Status, now.Ticked, now.Note));
    }

    [Theory]
    [InlineData("a | b", "a \\| b", "a | b")]
    [InlineData("`E01|Mode=1` only", "`E01\\|Mode=1` only", "`E01|Mode=1` only")]
    [InlineData("one ` mark | more", "one ` mark \\| more", "one ` mark | more")]
    [InlineData("first \r\n  second\n\nlast\n", "first<br>second<br><br>last", "first\nsecond\n\nlast")]
    [InlineData("tab\there", "tab here", "tab here")]
    [InlineData("| x | [ ] | y |", "\\| x \\| [ ] \\| y \\|", "| x | [ ] | y |")]
    public void A_note_stays_in_its_cell_and_comes_back_as_it_was_typed(string note, string cell, string read)
    {
        var (written, now) = Answer("DEC-02", true, note);
        Assert.Equal($"| Proposed | [x] | {cell} |", written);
        Assert.Equal(read, now.Note);
    }

    [Fact]
    public void Rows_with_other_forms_are_written_in_their_own_way()
    {
        Assert.Equal("| Open | [x] | note |", Answer("DEC-04", true, "note").Line);
        Assert.Equal("| Rejected | [ ] | Column B |", Answer("MAP-01", false, "Column B").Line);
        // Nobody escaped the pipe of the old note: it goes as a whole.
        Assert.Equal("| Rejected | [ ] | new |", Answer("MAP-01", false, "new", Plan.Replace("Missing replacement answer", "a | b")).Line);
        // Taking an answer back leaves an empty row; the same answer again writes nothing.
        Assert.Equal("| Rejected | [ ] |  |", Answer("MAP-01", false, "").Line);
        Assert.Equal(string.Empty, Answer("MAP-01", false, "Missing replacement answer").Line);
    }

    [Fact]
    public void Several_answers_go_in_together_or_not_at_all()
    {
        int Line(string id) => Decision(Plan, id).Line;
        var (text, edits) = DossierWriter.Answer(Plan, [new("MAP-01", Line("MAP-01"), false, "B"), new("DEC-01", Line("DEC-01"), true, "")]);
        OnlyThoseLines(Plan, text, edits);
        Assert.Equal(["DEC-01", "MAP-01"], edits.Select(x => x.Id));

        void Refused(DossierWriteProblem problem, params DossierAnswer[] answers) => Assert.Equal(problem, Assert.Throws<DossierWriteException>(() => DossierWriter.Answer(Plan, answers)).Problem);
        Refused(DossierWriteProblem.Settled, new("DEC-01", Line("DEC-01"), true, ""), new("DEC-03", Line("DEC-03"), false, "other"));
        Refused(DossierWriteProblem.Changed, new DossierAnswer("DEC-01", Line("DEC-02"), true, ""));
        Refused(DossierWriteProblem.Changed, new DossierAnswer("DEC-09", 0, true, ""));
        Refused(DossierWriteProblem.Form, new("DEC-01", Line("DEC-01"), true, ""), new("DEC-01", Line("DEC-01"), false, "x"));
    }

    [Fact]
    public void A_result_goes_into_the_status_and_the_evidence_keeps_what_it_had()
    {
        Assert.Equal("| TC-01 | AC-01 | High | User | - | Open `E01|Mode=1` | Shown | Passed | User 2026-12-28 14:05 Passed |", Result("TC-01", true, "").Line);
        var (line, now) = Result("TC-04", false, "Không có tệp | lần 2");
        Assert.Equal("| TC-04 | AC-02 | Low | User | - | Mail | Sent | Failed | Ảnh chụp<br>User 2026-12-28 14:05 Failed: Không có tệp \\| lần 2 |", line);
        Assert.Equal((DossierStates.Failed, "Ảnh chụp\nUser 2026-12-28 14:05 Failed: Không có tệp | lần 2"), (now.State, now.Evidence));
        // What the AI wrote into the status is not lost.
        Assert.EndsWith("| Failed | Harness \\| exit 0<br>Trước đó: Passed (LocalDB)<br>User 2026-12-28 14:05 Failed: x |", Result("TC-02", false, "x").Line);
        Assert.Equal("| TC-05 | AC-02 | Low | User | - | Mail | Sent | Passed | User 2026-12-28 14:05 Passed |", Result("TC-05", true, "").Line);
        Assert.Equal("| TC-07 | Open | Shown | Failed (User 2026-12-28 14:05: x) |", Result("TC-07", false, "x").Line);
    }

    [Fact]
    public void Only_tests_of_the_person_with_a_place_for_the_result_are_written()
    {
        DossierWriteProblem Problem(string id, int line) => Assert.Throws<DossierWriteException>(() => DossierWriter.Result(Tests, new DossierResult(id, line, true, ""), At)).Problem;
        Assert.Equal(DossierWriteProblem.Changed, Problem("TC-03", Test(Tests, "TC-03").Line));
        Assert.Equal(DossierWriteProblem.Changed, Problem("TC-01", Test(Tests, "TC-02").Line));
        Assert.False(Test(Tests, "TC-06").HasStatus);
        Assert.Equal(DossierWriteProblem.Form, Problem("TC-06", Test(Tests, "TC-06").Line));
    }
}

/// <summary>The same on disk: bytes that nobody changed stay, a copy comes first, and another file than the page showed is left alone.</summary>
public sealed class DossierStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-store-").FullName;
    private readonly string _issue;
    private readonly string _file;
    private readonly DossierStore _store;

    public DossierStoreTests()
    {
        _issue = Directory.CreateDirectory(Path.Combine(_root, "TASK", "ABC-1")).FullName;
        _file = Path.Combine(_issue, DossierReader.PlanFile);
        _store = new DossierStore(AppModeInfo.Create(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = Path.Combine(_root, "data") }).Build(), _root));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Version => TextFileCodec.Hash(File.ReadAllBytes(_file));

    private Task Change(Func<string, string> change, string? version = null) => _store.ChangeAsync(_issue, DossierReader.PlanFile, version ?? Version, change, CancellationToken.None);

    private static async Task<DossierWriteProblem> Refused(Func<Task> work) => (await Assert.ThrowsAsync<DossierWriteException>(work)).Problem;

    [Theory]
    [InlineData("utf-8", true, "a\r\nTênĐ\r\nc\r\n")]
    [InlineData("utf-8", false, "a\nTênĐ\nc")]
    [InlineData("utf-8", true, "a\r\nb\nTênĐ\r\rc\n")]
    [InlineData("utf-16", true, "a\r\nTênĐ\nc")]
    public async Task Every_other_byte_stays(string encoding, bool bom, string text)
    {
        // The bytes are put together here, not by the codec that is tested.
        byte[] Bytes(string content) => [.. !bom ? [] : encoding == "utf-8" ? new byte[] { 0xEF, 0xBB, 0xBF } : [0xFF, 0xFE], .. encoding == "utf-8" ? Encoding.UTF8.GetBytes(content) : Encoding.Unicode.GetBytes(content)];
        var before = Bytes(text);
        await File.WriteAllBytesAsync(_file, before);
        await Change(x => x.Replace("Tên", "Họ tên"));

        Assert.Equal(Bytes(text.Replace("Tên", "Họ tên")), await File.ReadAllBytesAsync(_file));
        var copy = Assert.Single(_store.List(_issue, new Dictionary<string, string> { [DossierReader.PlanFile] = Version }));
        Assert.Equal((DossierReader.PlanFile, false), (copy.File, copy.IsCurrent));
        Assert.Equal(before, await File.ReadAllBytesAsync(Path.Combine(_store.StoreOf(_issue), copy.Name)));
    }

    [Fact]
    public void Saving_a_text_file_keeps_its_byte_order_mark()
    {
        byte[] file = [0xEF, 0xBB, 0xBF, (byte)'a', 0x0D, 0x0A];
        var (text, format) = TextFileCodec.Decode(file);
        Assert.Equal(file, TextFileCodec.Encode(text, format));
        Assert.Equal(file[3..], TextFileCodec.Encode(text, format with { Bom = false }));
    }

    [Fact]
    public async Task A_file_that_is_another_one_or_is_held_is_left_alone()
    {
        await File.WriteAllTextAsync(_file, "one");
        var seen = Version;
        await File.WriteAllTextAsync(_file, "two");
        Assert.Equal(DossierWriteProblem.Changed, await Refused(() => Change(_ => "three", seen)));
        Assert.Equal(DossierWriteProblem.Form, await Refused(() => _store.ChangeAsync(_issue, "01-requirement.md", Version, _ => "x", CancellationToken.None)));
        var version = Version;
        await using (new FileStream(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Equal(DossierWriteProblem.Busy, await Refused(() => Change(_ => "three", version)));
        }

        // The same text, or a reader who refuses it, writes nothing and copies nothing.
        await Change(x => x);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Change(_ => throw new InvalidOperationException()));
        Assert.Equal("two", await File.ReadAllTextAsync(_file));
        Assert.False(Directory.Exists(Path.Combine(_root, "data")));
    }

    [Fact]
    public async Task A_copy_can_be_put_back_and_that_can_be_undone()
    {
        await File.WriteAllTextAsync(_file, "one");
        await Change(_ => "two is longer");
        await Change(_ => "3");
        IReadOnlyList<DossierCopy> List() => _store.List(_issue, new Dictionary<string, string> { [DossierReader.PlanFile] = Version });
        var copies = List();
        Assert.Equal(2, copies.Count);

        await _store.RestoreAsync(_issue, copies[1].Name, Version, CancellationToken.None);
        Assert.Equal("one", await File.ReadAllTextAsync(_file));
        Assert.Equal([false, false, true], List().Select(x => x.IsCurrent));
        await _store.RestoreAsync(_issue, List()[0].Name, Version, CancellationToken.None);
        Assert.Equal("3", await File.ReadAllTextAsync(_file));

        Assert.Equal(DossierWriteProblem.Changed, await Refused(() => _store.RestoreAsync(_issue, copies[1].Name, "older", CancellationToken.None)));
        Assert.Equal(DossierWriteProblem.Changed, await Refused(() => _store.RestoreAsync(_issue, "..\\..\\x", Version, CancellationToken.None)));
    }

    [Fact]
    public async Task Only_the_newest_copies_are_kept()
    {
        await File.WriteAllTextAsync(_file, "0");
        for (var n = 1; n <= DossierStore.MaxCopies + 3; n++)
        {
            await Change(_ => n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var kept = _store.List(_issue, new Dictionary<string, string>());
        Assert.Equal(DossierStore.MaxCopies, kept.Count);
        Assert.Equal((DossierStore.MaxCopies + 2).ToString(System.Globalization.CultureInfo.InvariantCulture), await File.ReadAllTextAsync(Path.Combine(_store.StoreOf(_issue), kept[0].Name)));
    }
}
