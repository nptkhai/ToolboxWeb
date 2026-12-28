using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>An answer to a decision, as its row holds it.</summary>
/// <param name="Line">Where the page saw the row; another place means the file changed.</param>
/// <param name="Ticked">[x]: the person agrees with the proposal, and a note adds to it. Without it the note replaces the proposal.</param>
public sealed record DossierAnswer(string Id, int Line, bool Ticked, string Note);

/// <summary>What came out of a test the person ran.</summary>
public sealed record DossierResult(string Id, int Line, bool Passed, string Note);

/// <param name="Line">Counted from 1.</param>
public sealed record DossierEdit(string Id, int Line, string Before, string After);

public enum DossierWriteProblem
{
    /// <summary>The row is not where the page saw it.</summary>
    Changed,

    /// <summary>The AI took the answer over already; another one goes through Bước 3 confirm.</summary>
    Settled,

    /// <summary>The row has another form than the workflow's.</summary>
    Form,

    /// <summary>The file is open in another program.</summary>
    Busy
}

public sealed class DossierWriteException(DossierWriteProblem problem, string id = "") : Exception($"{problem} {id}")
{
    public DossierWriteProblem Problem { get; } = problem;
    public string Id { get; } = id;
}

/// <summary>
/// Changes the few cells of a dossier that belong to the person (docs/AI_WORK_PLAN.md, stage 1b):
/// Confirm and User response / note of a decision, Status and Evidence of a test they run. Pure:
/// text in, text out. Every other character stays, line endings too. The result is read again with
/// <see cref="DossierReader"/>, and an answer that does not come back as it was given is refused.
/// </summary>
public static partial class DossierWriter
{
    private const int AnswerColumns = 3;

    public static (string Text, IReadOnlyList<DossierEdit> Edits) Answer(string plan, IReadOnlyList<DossierAnswer> answers)
    {
        if (answers.DistinctBy(x => x.Line).Count() != answers.Count)
        {
            throw new DossierWriteException(DossierWriteProblem.Form);
        }

        var known = DossierReader.Decisions(new MarkdownOutline(plan));
        var (text, edits) = Change(plan, answers.Select(answer =>
        {
            var row = known.FirstOrDefault(x => x.Decision.Id == answer.Id && x.Decision.Line == answer.Line && answer.Line > 0) ?? throw new DossierWriteException(DossierWriteProblem.Changed, answer.Id);
            return row.Decision.IsSettled ? throw new DossierWriteException(DossierWriteProblem.Settled, answer.Id)
                : row.Columns != AnswerColumns ? throw new DossierWriteException(DossierWriteProblem.Form, answer.Id)
                : (answer.Id, answer.Line, (Func<string, string>)(line => AnswerLine(line, row.Decision.Ticked, answer)));
        }));

        var now = DossierReader.Decisions(new MarkdownOutline(text));
        foreach (var (answer, before) in answers.Select(x => (x, known.First(y => y.Decision.Id == x.Id).Decision)))
        {
            var after = now.FirstOrDefault(x => x.Decision.Id == answer.Id)?.Decision;
            if (now.Count != known.Count || after is null || after.Line != answer.Line || after.Status != before.Status || after.Ticked != answer.Ticked || after.Note != DossierReader.Clean(Lines(answer.Note)))
            {
                throw new DossierWriteException(DossierWriteProblem.Form, answer.Id);
            }
        }

        return (text, edits);
    }

    /// <param name="at">The person's own time.</param>
    public static (string Text, IReadOnlyList<DossierEdit> Edits) Result(string tests, DossierResult result, DateTime at)
    {
        var known = DossierReader.Tests(new MarkdownOutline(tests));
        var row = known.FirstOrDefault(x => x.Test.Id == result.Id && x.Test.Line == result.Line && x.Test.Who == "user") ?? throw new DossierWriteException(DossierWriteProblem.Changed, result.Id);
        if (row.Status < 0)
        {
            throw new DossierWriteException(DossierWriteProblem.Form, result.Id);
        }

        var (text, edits) = Change(tests, [(result.Id, result.Line, line => ResultLine(line, row, result, at))]);
        var now = DossierReader.Tests(new MarkdownOutline(text));
        var after = now.FirstOrDefault(x => x.Test.Line == result.Line)?.Test;
        return now.Count == known.Count && after?.State == (result.Passed ? DossierStates.Passed : DossierStates.Failed) && after == row.Test with { State = after.State, Status = after.Status, Evidence = after.Evidence }
            ? (text, edits)
            : throw new DossierWriteException(DossierWriteProblem.Form, result.Id);
    }

    private static string AnswerLine(string line, bool wasTicked, DossierAnswer answer)
    {
        var cells = MarkdownOutline.Spans(line, AnswerColumns);
        // A pipe nobody escaped splits the note: all that stands behind the box is the note.
        var changed = cells.Count > AnswerColumns
            ? line[..cells[2].Start] + Padded(Escaped(answer.Note)) + "|"
            : With(line, AnswerColumns, 2, Escaped(answer.Note));
        if (answer.Ticked == wasTicked)
        {
            return changed;
        }

        var box = cells[1];
        return changed[..box.Start] + Box().Replace(changed.Substring(box.Start, box.Length), answer.Ticked ? "[x]" : "[ ]", 1) + changed[(box.Start + box.Length)..];
    }

    private static string ResultLine(string line, DossierReader.TestRow row, DossierResult result, DateTime at)
    {
        var cells = MarkdownOutline.Spans(line, row.Columns);
        if (cells.Count > row.Columns)
        {
            // Which cell is the status cannot be told.
            throw new DossierWriteException(DossierWriteProblem.Form, result.Id);
        }

        var word = result.Passed ? "Passed" : "Failed";
        var said = $"User {at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";
        var note = Escaped(result.Note);
        // What the AI wrote stays: its remark in the status moves to the evidence, and the evidence only grows.
        var status = Raw(line, cells, row.Status);
        var before = PlainStatus().IsMatch(status) ? string.Empty : "Trước đó: " + status;
        if (row.Evidence < 0)
        {
            var remark = string.Join("; ", new[] { note.Length == 0 ? said : $"{said}: {note}", before }.Where(x => x.Length > 0));
            return With(line, row.Columns, row.Status, $"{word} ({remark})");
        }

        var evidence = Raw(line, cells, row.Evidence);
        var parts = new[] { NoText().IsMatch(evidence) ? string.Empty : evidence, before, note.Length == 0 ? $"{said} {word}" : $"{said} {word}: {note}" };
        // The later cell first: the place of the other one stays.
        var values = new[] { (Column: row.Status, Value: word), (Column: row.Evidence, Value: string.Join("<br>", parts.Where(x => x.Length > 0))) };
        return values.OrderByDescending(x => x.Column).Aggregate(line, (text, x) => With(text, row.Columns, x.Column, x.Value));
    }

    private static string Raw(string line, IReadOnlyList<MarkdownCell> cells, int column) => column < cells.Count ? line.Substring(cells[column].Start, cells[column].Length).Trim() : string.Empty;

    /// <summary>The line with another text in one cell; cells it does not have yet are added.</summary>
    private static string With(string line, int columns, int column, string value)
    {
        var cells = MarkdownOutline.Spans(line, columns);
        if (column < cells.Count)
        {
            var end = cells[column].Start + cells[column].Length;
            return line[..cells[column].Start] + Padded(value) + (end < line.TrimEnd().Length ? line[end..] : "|");
        }

        var text = new StringBuilder(line.TrimEnd());
        if (text[^1] != '|' || cells.Count > 0 && cells[^1].Start + cells[^1].Length == text.Length)
        {
            text.Append(" |");
        }

        for (var i = cells.Count; i < column; i++)
        {
            text.Append("  |");
        }

        return text.Append(Padded(value)).Append('|').ToString();
    }

    private static string Padded(string value) => value.Length == 0 ? "  " : $" {value} ";

    /// <summary>A note on one line of a table: line breaks as &lt;br&gt;, pipes escaped.</summary>
    private static string Escaped(string note) => Lines(note).Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal);

    /// <summary>A note as it can be written: no control characters, no spaces around its lines.</summary>
    private static string Lines(string note) =>
        string.Join('\n', note.ReplaceLineEndings("\n").Split('\n').Select(x => new string(x.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim())).Trim();

    private static (string Text, IReadOnlyList<DossierEdit> Edits) Change(string text, IEnumerable<(string Id, int Line, Func<string, string> Change)> changes)
    {
        var places = LinePlaces(text);
        var edits = new List<DossierEdit>();
        var result = text;
        // From the end of the file on, so that the places before stay right.
        foreach (var (id, number, change) in changes.ToList().OrderByDescending(x => x.Line))
        {
            var (start, length) = places[number - 1];
            var before = text.Substring(start, length);
            var after = change(before);
            if (after != before)
            {
                edits.Insert(0, new DossierEdit(id, number, before, after));
                result = result[..start] + after + result[(start + length)..];
            }
        }

        return (result, edits);
    }

    /// <summary>Lines as <see cref="MarkdownOutline"/> counts them: CRLF, LF and CR each end one.</summary>
    private static List<(int Start, int Length)> LinePlaces(string text)
    {
        var places = new List<(int, int)>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\r' or '\n'))
            {
                continue;
            }

            places.Add((start, i - start));
            i += text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 1 : 0;
            start = i + 1;
        }

        places.Add((start, text.Length - start));
        return places;
    }

    [GeneratedRegex(@"\[[ xX]?\]")]
    private static partial Regex Box();

    // Words that say no more than the state itself.
    [GeneratedRegex(@"^\W*(?:(?:suggested\s*/?\s*)?(?:not run)?|passed|failed)\W*\z", RegexOptions.IgnoreCase)]
    private static partial Regex PlainStatus();

    [GeneratedRegex(@"^[\s\-–—]*\z")]
    private static partial Regex NoText();
}
