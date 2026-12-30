using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// Reads the files a workflow keeps for an issue (TASK\issues\PROJECT\KEY): the
/// requirement, the analysis with its decisions and Scope Lock, the execution log and the test
/// cases. Pure: text in, <see cref="Dossier"/> out. The files belong to the workflow, so the reader
/// follows their form; what it cannot read it names in <see cref="Dossier.Problems"/>.
/// </summary>
public static partial class DossierReader
{
    public const string RequirementFile = "01-requirement.md";
    public const string PlanFile = "02-analysis-and-plan.md";
    public const string LogFile = "03-execution-log.md";
    public const string TestsFile = "04-test-cases.md";
    public const string HandoverFile = "05-handover.md";
    public const string SubtasksFile = "06-subtasks.md";

    /// <summary>The folder every new issue is copied from; never an issue itself.</summary>
    public const string TemplateKey = "ISSUE-001";

    private static readonly string[] SourceSeparators = [",", ";"];

    public static bool IsKey(string name) => IssueKey().IsMatch(name) && name != TemplateKey;

    public static Dossier Read(string key, DossierFiles files, DossierPlaces places)
    {
        var requirement = new MarkdownOutline(files.Requirement);
        var plan = new MarkdownOutline(files.Plan);
        var log = new MarkdownOutline(files.Log);
        var tests = new MarkdownOutline(files.Tests);
        var problems = new List<string>();

        var metadata = Fields(requirement, "Metadata");
        var preview = Fields(plan, "Implementation Preview");
        var place = Fields(log, "Source Scope", "Phạm vi source");
        var sources = Sources(Value(place, "Source scope"));
        if (sources.Count == 0)
        {
            sources = Sources(Value(metadata, "Source scope") ?? SourceScope(log) ?? SourceScope(requirement));
        }

        // The log says which workflow it is; those of Docs-as-State say nothing.
        var workflow = Value(place, "Workflow") is { } name ? AgentWorkflow.All.FirstOrDefault(x => name.StartsWith(x.Mark, StringComparison.OrdinalIgnoreCase)) ?? AgentWorkflow.Docs : AgentWorkflow.Docs;
        var steps = Steps(log, workflow);
        var hasTable = steps.Count > 0;
        if (!hasTable)
        {
            steps = DossierStepLines.Read(log, workflow);
        }

        if (files.Log is null)
        {
            problems.Add("noLog");
        }
        else if (!hasTable)
        {
            // Read from its lines or not at all: either way the person should know.
            problems.Add(steps.Count > 0 ? "stepLines" : "noSteps");
        }

        if (steps.Any(x => x.State == DossierStates.Unknown))
        {
            problems.Add("stepWords");
        }

        var decisions = Decisions(plan).Select(x => x.Decision).ToList();
        if (decisions.Any(x => x.Line == 0 || x.Status.Length == 0))
        {
            problems.Add("decision");
        }

        var changes = Preview(plan, places, sources);
        var (scope, approved) = Scope(plan, changes, places, sources);
        var changedNow = Changed(log, places, sources);
        var planned = steps.FirstOrDefault(x => x.Number == workflow.Plan)?.State is DossierStates.Ready or DossierStates.Done;
        // "… hash", "… hash (SHA-256)", in the log or in the plan. The other workflows keep none: there the statuses say it.
        var confirmed = decisions.Count == 0 || (workflow != AgentWorkflow.Docs ? decisions.All(x => x.IsSettled) : Fields(log, "Scope And Changes", "Phạm vi và thay đổi").Concat(Fields(plan, "Decision Record"))
            .Any(x => x.Name.StartsWith("Decision Record confirmation hash", StringComparison.OrdinalIgnoreCase) && Digest().IsMatch(x.Value)));

        return new Dossier
        {
            Key = key,
            Workflow = workflow.Id,
            Title = Title(requirement, metadata, key),
            Sources = sources,
            Target = Value(preview, "Target screen/form/popup") ?? string.Empty,
            Steps = steps,
            Criteria = Criteria(requirement),
            Decisions = decisions,
            Preview = changes,
            Scope = scope,
            IsLocked = approved && planned && confirmed,
            Changed = changedNow,
            Tests = Tests(tests).Select(x => x.Test).ToList(),
            Commands = Commands(log),
            Proposed = Proposed(new MarkdownOutline(files.Subtasks)),
            Problems = problems
        };
    }

    // ------------------------------------------------------------------ requirement

    private static string Title(MarkdownOutline requirement, IReadOnlyList<DossierField> metadata, string key)
    {
        var title = Value(metadata, "Task name") ?? Value(metadata, "Summary");
        if (string.IsNullOrWhiteSpace(title))
        {
            var heading = requirement.Sections.FirstOrDefault(x => x.Level == 1)?.Title ?? string.Empty;
            title = heading.StartsWith(key, StringComparison.OrdinalIgnoreCase) ? heading[key.Length..].Trim(' ', '-', '–', ':') : heading;
        }

        return MarkdownOutline.Plain(title.Split('\n')[0]);
    }

    private static List<string> Sources(string? text)
    {
        // "edu,web (command ...)" and "`edu`": the words after the names are remarks.
        var names = Remark().Replace((text ?? string.Empty).Split('\n')[0].Replace("`", string.Empty), string.Empty);
        return names.Split(SourceSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Split(' ')[0].TrimEnd('.'))
            .Where(x => x.Length > 0 && !x.Equals("AUTO", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>"SOURCE_SCOPE = web | ALLOWED_SOURCE_ROOTS = …", the way the prompts name it, for files without the field.</summary>
    private static string? SourceScope(MarkdownOutline outline) =>
        outline.Prose.Select(x => ScopeName().Match(x)).FirstOrDefault(x => x.Success)?.Groups[1].Value;

    private static List<DossierCriterion> Criteria(MarkdownOutline requirement)
    {
        var found = new List<DossierCriterion>();
        foreach (var row in requirement.Tables(requirement.Whole).SelectMany(x => x.Rows))
        {
            // ID | Status | Expected behavior | Source, in either language.
            if (row.Cells.Count >= 3 && CriterionId().Match(MarkdownOutline.Plain(row.Cells[0])) is { Success: true } id && found.All(x => x.Id != id.Value))
            {
                found.Add(new DossierCriterion(id.Value, Clean(row.Cells[2]), MarkdownOutline.Plain(row.Cells[1]), row.Cells.Count > 3 ? Clean(row.Cells[3]) : string.Empty));
            }
        }

        return found;
    }

    // ------------------------------------------------------------------ analysis and plan

    /// <param name="Columns">Columns of the table with the person's answer; 0 without one.</param>
    internal sealed record DecisionRow(DossierDecision Decision, int Columns);

    /// <summary>The decisions of 02-analysis-and-plan.md, with what is needed to write an answer.</summary>
    internal static List<DecisionRow> Decisions(MarkdownOutline plan)
    {
        // Work in parts keeps a Decision Record per part; what was replaced has blocks of the same names.
        // "DEC-01 - <Topic>" is the template nobody filled in yet, not a question.
        return plan.Sections.Where(x => DecisionHeading().Match(x.Title) is { Success: true } head && !Placeholder().IsMatch(head.Groups[2].Value) && plan.IsCurrent(x)).Select(x => Decision(plan, x))
            .GroupBy(x => x.Decision.Id, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.FirstOrDefault(y => y.Decision.Line > 0) ?? x.First())
            .ToList();
    }

    private static DecisionRow Decision(MarkdownOutline plan, MarkdownSection block)
    {
        var head = DecisionHeading().Match(block.Title);
        var body = plan.Head(block);
        string? question = null, proposal = null, evidence = null;
        var required = true;
        var more = new List<DossierField>();
        foreach (var field in plan.Fields(body))
        {
            var name = field.Name.ToLowerInvariant();
            if (question is null && name is "exact question" or "question" or "câu hỏi")
            {
                question = Clean(field.Value);
            }
            else if (proposal is null && (name.StartsWith("proposed", StringComparison.Ordinal) || name.StartsWith("current/proposed", StringComparison.Ordinal) || name.StartsWith("đề xuất", StringComparison.Ordinal)))
            {
                proposal = Clean(field.Value);
            }
            else if (evidence is null && name is "evidence" or "bằng chứng")
            {
                evidence = Clean(field.Value);
            }
            else if (name is "required" or "bắt buộc")
            {
                required = !field.Value.TrimStart('*', ' ').StartsWith("No", StringComparison.OrdinalIgnoreCase) && !field.Value.StartsWith("Không", StringComparison.OrdinalIgnoreCase);
            }
            else if (field.Value.Length > 0)
            {
                more.Add(field with { Value = Clean(field.Value) });
            }
        }

        // The person's row: Status | Confirm | User response / note.
        var table = plan.Tables(body).LastOrDefault(x => x.Header.Count >= 3 && x.Header[1].Equals("Confirm", StringComparison.OrdinalIgnoreCase));
        var row = table?.Rows.FirstOrDefault();
        var box = row is { Cells.Count: >= 2 } ? CheckBox().Match(row.Cells[1]) : Match.Empty;
        var status = row is null ? string.Empty : DecisionStatus(MarkdownOutline.Plain(row.Cells[0]));
        return new DecisionRow(new DossierDecision(
            head.Groups[1].Value.ToUpperInvariant(), MarkdownOutline.Plain(head.Groups[2].Value), question, proposal, evidence, required, more,
            status, box.Success && box.Groups[1].Value.Trim().Length > 0,
            row is null ? string.Empty : Clean(string.Join(" | ", row.Cells.Skip(2))),
            box.Success && status.Length > 0 ? row!.Line : 0), table?.Header.Count ?? 0);
    }

    private static string DecisionStatus(string text) =>
        new[] { "Open", "Proposed", "Confirmed", "Rejected", "Not applicable" }.FirstOrDefault(x => text.StartsWith(x, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

    private static List<DossierChange> Preview(MarkdownOutline plan, DossierPlaces places, IReadOnlyList<string> sources)
    {
        var changes = new List<DossierChange>();
        if (plan.Section("Implementation Preview") is not { } section)
        {
            return changes;
        }

        foreach (var table in plan.Tables(section).Where(x => x.Header.Count > 0 && x.Header[0].Equals("Action", StringComparison.OrdinalIgnoreCase)))
        {
            var repo = Column(table, "Repository", "Repo");
            var file = Column(table, "File/DB object", "File", "File/đối tượng DB");
            var form = Column(table, "Form/Class", "Form/lớp");
            var block = Column(table, "Method/Block", "Hàm/khối");
            var change = Column(table, "Intended change", "Thay đổi dự kiến");
            var criteria = Column(table, "AC");
            var decision = Column(table, "Decision dependency", "Phụ thuộc quyết định");
            foreach (var row in table.Rows)
            {
                var where = MarkdownOutline.Plain(Cell(row, repo));
                changes.Add(new DossierChange(
                    Action(MarkdownOutline.Plain(row.Cells[0])), where, Clean(Cell(row, file)), Clean(Cell(row, form)), Clean(Cell(row, block)), Clean(Cell(row, change)),
                    Clean(Cell(row, criteria)), Clean(Cell(row, decision)), Paths(Cell(row, file), places, RepoOf(where, places) ?? Only(sources))));
            }
        }

        return changes;
    }

    private static string Action(string text) => text.ToLowerInvariant() switch
    {
        var x when x.StartsWith("will change", StringComparison.Ordinal) => "will",
        var x when x.StartsWith("conditional", StringComparison.Ordinal) => "conditional",
        var x when x.StartsWith("read-only", StringComparison.Ordinal) || x.StartsWith("read only", StringComparison.Ordinal) => "read",
        var x when x.StartsWith("no change", StringComparison.Ordinal) => "none",
        _ => "unknown"
    };

    private static (List<DossierPath> Paths, bool Approved) Scope(MarkdownOutline plan, IReadOnlyList<DossierChange> preview, DossierPlaces places, IReadOnlyList<string> sources)
    {
        var paths = new List<DossierPath>();
        if (plan.Section("Scope Lock") is { } section)
        {
            // The lines right under the heading, then its parts: allowed changes and allowed new files.
            var parts = plan.Sections.Where(x => x.First > section.First && x.First < section.End && !OutOfScope().IsMatch(x.Title)).Select(plan.Head).Prepend(plan.Head(section));
            foreach (var part in parts)
            {
                paths.AddRange(plan.Tables(part).SelectMany(x => x.Rows.SelectMany(row => Paths(Cell(row, PathColumn(x)), places, Only(sources)))));
                if (part.Title.Contains("New", StringComparison.OrdinalIgnoreCase))
                {
                    paths.AddRange(Paths(plan.Text(part), places, Only(sources)));
                }
            }
        }

        var approved = paths.Count > 0;
        var files = approved ? paths : preview.Where(x => x.Action == "will").SelectMany(x => x.Paths).ToList();
        return (files.Distinct().ToList(), approved);
    }

    private static int PathColumn(MarkdownTable table)
    {
        for (var i = 0; i < table.Header.Count; i++)
        {
            if (table.Header[i].Contains("path", StringComparison.OrdinalIgnoreCase) || table.Header[i].StartsWith("File", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    // ------------------------------------------------------------------ execution log

    private static List<DossierStep> Steps(MarkdownOutline log, AgentWorkflow workflow)
    {
        var table = log.Tables(log.Whole).FirstOrDefault(x => x.Rows.Count(row => StepName().IsMatch(MarkdownOutline.Plain(row.Cells.Count > 0 ? row.Cells[0] : string.Empty))) >= 3);
        return table is null
            ? []
            : table.Rows.Select(row => (Row: row, Name: StepName().Match(MarkdownOutline.Plain(row.Cells[0]))))
                .Where(x => x.Name.Success && NumberOf(x.Name.Groups[1].Value, workflow) >= 0)
                .Select(x =>
                {
                    var text = MarkdownOutline.Plain(Cell(x.Row, 1));
                    return new DossierStep(NumberOf(x.Name.Groups[1].Value, workflow), StepState(text), text, Clean(Cell(x.Row, 2)), Clean(Cell(x.Row, 3)));
                })
                .OrderBy(x => x.Number)
                .ToList();
    }

    /// <summary>"2a" is the second step of three. Step 0 makes the folder; -1 is none of the workflow.</summary>
    private static int NumberOf(string label, AgentWorkflow workflow) => label == "0" ? 0 : workflow.StepOf(label) is > 0 and var number ? number : -1;

    internal static string StepState(string text)
    {
        var words = text.Trim().ToLowerInvariant();
        // Work in parts: "CUM-01 Done (…); CUM-02..CUM-08 Pending approval". The step is over when all of them are.
        var parts = words.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 1 && parts.All(x => PartName().IsMatch(x)))
        {
            var states = parts.Select(x => StepState(PartName().Replace(x, string.Empty))).Distinct().ToList();
            return states.Count == 1 ? states[0]
                : states.Contains(DossierStates.Unknown) ? DossierStates.Unknown
                : states.Contains(DossierStates.Blocked) ? DossierStates.Blocked
                : states.All(x => x is DossierStates.Done or DossierStates.Skipped) ? DossierStates.Done
                : states.All(x => x is DossierStates.Done or DossierStates.Skipped or DossierStates.Ready) ? DossierStates.Ready
                : DossierStates.Pending;
        }

        return words switch
        {
            // "Done - Ready for approval": the plan is written, the person has not approved it.
            _ when words.Contains("ready for approval", StringComparison.Ordinal) => DossierStates.Ready,
            _ when words.StartsWith("done", StringComparison.Ordinal) || words.StartsWith("complete", StringComparison.Ordinal) || words.StartsWith("created", StringComparison.Ordinal)
                || words.StartsWith("reused", StringComparison.Ordinal) => DossierStates.Done,
            _ when words.StartsWith("approved", StringComparison.Ordinal) => DossierStates.Ready,
            _ when words.StartsWith("blocked", StringComparison.Ordinal) => DossierStates.Blocked,
            _ when words.StartsWith("pending", StringComparison.Ordinal) || words.StartsWith("not run", StringComparison.Ordinal) || words.StartsWith("not requested", StringComparison.Ordinal)
                || words.StartsWith("not started", StringComparison.Ordinal) || words.StartsWith("in progress", StringComparison.Ordinal) || words.Length == 0 => DossierStates.Pending,
            _ when words.StartsWith("not applicable", StringComparison.Ordinal) || words.StartsWith("skipped", StringComparison.Ordinal) => DossierStates.Skipped,
            // "Previous implementation superseded": what was done no longer counts, the step is to be done again.
            _ when words.StartsWith("superseded", StringComparison.Ordinal) || (words.StartsWith("previous", StringComparison.Ordinal) && words.Contains("superseded", StringComparison.Ordinal)) => DossierStates.Pending,
            _ when VietnameseDone().IsMatch(words) => DossierStates.Done,
            _ => DossierStates.Unknown
        };
    }

    private static List<DossierPath> Changed(MarkdownOutline log, DossierPlaces places, IReadOnlyList<string> sources) =>
        log.Section("Scope And Changes", "Phạm vi và thay đổi") is not { } section
            ? []
            : log.Fields(section)
                .Where(x => x.Name.StartsWith("Actual changed files", StringComparison.OrdinalIgnoreCase))
                .SelectMany(x => Paths(x.Value, places, Only(sources)))
                .Distinct()
                .ToList();

    private static List<DossierCommand> Commands(MarkdownOutline log)
    {
        var commands = new List<DossierCommand>();
        foreach (var table in log.Tables(log.Whole).Where(x => Column(x, "Command", "Lệnh") >= 0 && Column(x, "Exit code", "Mã thoát") >= 0))
        {
            var command = Column(table, "Command", "Lệnh");
            var exit = Column(table, "Exit code", "Mã thoát");
            var status = Column(table, "Status", "Trạng thái", "Kết quả");
            foreach (var row in table.Rows)
            {
                var text = MarkdownOutline.Plain(Cell(row, status));
                commands.Add(new DossierCommand(
                    command == 0 ? string.Empty : MarkdownOutline.Plain(row.Cells[0]), Clean(Cell(row, command)), MarkdownOutline.Plain(Cell(row, exit)), ResultState(text), text,
                    Clean(string.Join(" | ", row.Cells.Skip(status + 1)))));
            }
        }

        return commands;
    }

    // ------------------------------------------------------------------ test cases

    /// <param name="Status">Its column, counted from 0; -1 when the table has none.</param>
    /// <param name="Evidence">The same for the evidence.</param>
    internal sealed record TestRow(DossierTest Test, int Columns, int Status, int Evidence);

    /// <summary>The tests of 04-test-cases.md, with what is needed to write a result.</summary>
    internal static List<TestRow> Tests(MarkdownOutline tests)
    {
        var found = new List<TestRow>();
        foreach (var table in tests.Tables(tests.Whole))
        {
            var steps = Column(table, "Steps", "Các bước", "Bước", "Thao tác");
            var expected = Column(table, "Expected", "Kết quả mong đợi", "Mong đợi");
            if (steps < 0 || expected < 0)
            {
                // The coverage table names tests too.
                continue;
            }

            var who = Column(table, "Executor", "Người chạy", "Người thực hiện");
            var status = Column(table, "Status", "Trạng thái");
            var evidence = Column(table, "Evidence", "Bằng chứng");
            foreach (var row in table.Rows.Where(x => x.Cells.Count > 1 && TestId().IsMatch(MarkdownOutline.Plain(x.Cells[0]))))
            {
                var executor = MarkdownOutline.Plain(Cell(row, who));
                var text = MarkdownOutline.Plain(Cell(row, status));
                found.Add(new TestRow(new DossierTest(
                    MarkdownOutline.Plain(row.Cells[0]), Clean(Cell(row, Column(table, "AC"))), MarkdownOutline.Plain(Cell(row, Column(table, "Priority", "Ưu tiên"))),
                    executor.Contains("Agent", StringComparison.OrdinalIgnoreCase) && !executor.Contains("User", StringComparison.OrdinalIgnoreCase) ? "agent" : "user",
                    executor, Clean(Cell(row, Column(table, "Preparation/Data", "Precondition", "Tiền điều kiện", "Chuẩn bị/dữ liệu", "Chuẩn bị"))), Clean(Cell(row, steps)), Clean(Cell(row, expected)),
                    ResultState(text), text, Clean(Cell(row, evidence)), row.Line, status >= 0), table.Header.Count, status, evidence));
            }
        }

        return found;
    }

    internal static string ResultState(string text)
    {
        var words = text.Trim().ToLowerInvariant();
        return words.StartsWith("passed", StringComparison.Ordinal) ? DossierStates.Passed
            : words.StartsWith("failed", StringComparison.Ordinal) ? DossierStates.Failed
            : words.StartsWith("not applicable", StringComparison.Ordinal) ? DossierStates.Skipped
            : DossierStates.NotRun;
    }

    // ------------------------------------------------------------------ proposed subtasks

    private static List<DossierSubtask> Proposed(MarkdownOutline file)
    {
        var found = new List<DossierSubtask>();
        foreach (var table in file.Tables(file.Whole).Where(x => Column(x, "Title") >= 0 && Column(x, "Hours") >= 0))
        {
            foreach (var row in table.Rows)
            {
                string Text(string name) => Clean(Cell(row, Column(table, name)));
                if (Text("Title") is { Length: > 0 } title && !title.StartsWith('<'))
                {
                    var hours = Figure().Match(Text("Hours")) is { Success: true } figure && decimal.TryParse(figure.Value.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : (decimal?)null;
                    found.Add(new DossierSubtask(title, Text("Work"), int.TryParse(Text("Points"), out var points) ? points : null, hours, Text("Reason")));
                }
            }
        }

        return found;
    }

    // ------------------------------------------------------------------ paths

    /// <summary>The files a text names, mostly in `code`: relative to a repository, with its name in front, or in full.</summary>
    internal static List<DossierPath> Paths(string text, DossierPlaces places, string? repo)
    {
        var tokens = Code().Matches(text).Select(x => x.Groups[1].Value).ToList();
        if (tokens.Count == 0 && !text.Contains('\n'))
        {
            tokens.Add(MarkdownOutline.Plain(text));
        }

        return tokens.Select(x => PathOf(x, places, repo)).OfType<DossierPath>().Distinct().ToList();
    }

    private static DossierPath? PathOf(string token, DossierPlaces places, string? repo)
    {
        var path = LineSuffix().Replace(token.Trim().Trim('"', '\''), string.Empty).Replace('/', '\\').TrimEnd('\\');
        if (path.StartsWith(places.Root + "\\", StringComparison.OrdinalIgnoreCase))
        {
            path = path[(places.Root.Length + 1)..];
            repo = null;
        }

        if (DatabaseObject().IsMatch(path))
        {
            return new DossierPath(string.Empty, path, DossierPath.Database);
        }

        if (path.Contains(':') || path.Contains("..", StringComparison.Ordinal) || path.StartsWith('\\') || !FileName().IsMatch(path))
        {
            return null;
        }

        var cut = path.IndexOf('\\');
        var first = cut > 0 ? path[..cut] : string.Empty;
        if (first.Equals("TASK", StringComparison.OrdinalIgnoreCase) || first.Equals("attachments", StringComparison.OrdinalIgnoreCase) || DossierFile().IsMatch(path))
        {
            return new DossierPath(string.Empty, path[(path.LastIndexOf('\\') + 1)..], DossierPath.Script);
        }

        if (RepoOf(first, places) is { } named)
        {
            return new DossierPath(named, path[(cut + 1)..], DossierPath.File);
        }

        // A bare file name says neither the repository nor the folder: nothing to compare with git.
        return cut < 0 && repo is null ? null : new DossierPath(repo ?? string.Empty, path, DossierPath.File);
    }

    private static string? RepoOf(string name, DossierPlaces places) => places.Repos.FirstOrDefault(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string? Only(IReadOnlyList<string> sources) => sources.Count == 1 ? sources[0] : null;

    // ------------------------------------------------------------------ small helpers

    private static IReadOnlyList<DossierField> Fields(MarkdownOutline outline, params string[] section) => outline.Section(section) is { } found ? outline.Fields(found) : [];

    private static string? Value(IReadOnlyList<DossierField> fields, string name) =>
        fields.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value is { Length: > 0 } value ? value : null;

    private static int Column(MarkdownTable table, params string[] names)
    {
        for (var i = 0; i < table.Header.Count; i++)
        {
            if (names.Contains(table.Header[i], StringComparer.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Cell(MarkdownRow row, int index) => index >= 0 && index < row.Cells.Count ? row.Cells[index] : string.Empty;

    // The page writes text, so only line breaks and asterisks go; `code` marks stay for it to draw.
    internal static string Clean(string text) => LineBreak().Replace(text, "\n").Replace("**", string.Empty).Trim();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*-\d+\z")]
    private static partial Regex IssueKey();

    [GeneratedRegex(@"^((?:DEC|MAP)-[A-Za-z]?\d+[A-Za-z]?)\b\s*[-–—:.]?\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionHeading();

    [GeneratedRegex(@"^<[^<>]+>\z")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^\W*\[([ xX]?)\]")]
    internal static partial Regex CheckBox();

    [GeneratedRegex(@"^([0-8][a-c]?)\s*[-–—.:]\s*\S")]
    private static partial Regex StepName();

    // "cum-01", "cum-02..cum-08", "cum-01, cum-03" in front of what is said of them.
    [GeneratedRegex(@"^[a-z]+-\d+(?:\s*(?:\.\.|…|,|-|–)\s*(?:[a-z]+-)?\d+)*\s*:?\s+")]
    private static partial Regex PartName();

    // "đã triển khai phương án A", but not "đã triển khai một phần".
    [GeneratedRegex(@"^(?:(?:đã )?hoàn thành|đã (?:triển khai|xong))\b(?!.*(?:một phần|chưa|dự thảo))")]
    private static partial Regex VietnameseDone();

    [GeneratedRegex(@"\bSOURCE_SCOPE\s*=\s*`?(\w[\w.-]*(?:\s*,\s*\w[\w.-]*)*)")]
    private static partial Regex ScopeName();

    [GeneratedRegex(@"^AC-\d+[A-Za-z]?")]
    private static partial Regex CriterionId();

    [GeneratedRegex(@"^TC-\w+")]
    private static partial Regex TestId();

    [GeneratedRegex(@"\s*\(.*$")]
    private static partial Regex Remark();

    [GeneratedRegex("`([^`\n]+)`")]
    private static partial Regex Code();

    [GeneratedRegex(@"(?::\d+(?:[-–,]\d+)*)\z")]
    private static partial Regex LineSuffix();

    [GeneratedRegex(@"(?:^|\\)[^\\/:*?""<>|]+\.[A-Za-z][A-Za-z0-9]{0,9}\z")]
    private static partial Regex FileName();

    [GeneratedRegex(@"^(?:\[?\w+\]?\.)?\[?dbo\]?\.\[?\w+\]?\z", RegexOptions.IgnoreCase)]
    private static partial Regex DatabaseObject();

    // 08-db_script_KEY.sql and the other numbered files of the issue's own folder.
    [GeneratedRegex(@"^\d\d-[^\\]+\z")]
    private static partial Regex DossierFile();

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex Figure();

    // SHA-256, though not every one was copied in full.
    [GeneratedRegex(@"\b[0-9a-fA-F]{40,64}\b")]
    private static partial Regex Digest();

    [GeneratedRegex(@"out of scope|ngoài phạm vi|không chọn", RegexOptions.IgnoreCase)]
    private static partial Regex OutOfScope();

    [GeneratedRegex(@"\s*<br\s*/?>\s*", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();
}
