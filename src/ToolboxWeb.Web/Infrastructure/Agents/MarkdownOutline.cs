using System.Text;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <param name="Line">Its line in the file, counted from 1.</param>
internal sealed record MarkdownRow(IReadOnlyList<string> Cells, int Line);

/// <param name="Start">Where it begins in its line, right after the pipe before it.</param>
/// <param name="Length">Up to the pipe after it, the spaces around the text included.</param>
internal sealed record MarkdownCell(int Start, int Length, string Text);

internal sealed record MarkdownTable(IReadOnlyList<string> Header, IReadOnlyList<MarkdownRow> Rows);

/// <summary>A heading with the lines under it, up to the next heading of the same or a higher level.</summary>
internal sealed record MarkdownSection(int Level, string Title, int First, int End);

/// <summary>
/// Just enough Markdown to find the headings, tables and "- Label: value" lines of a dossier, each
/// with its line number. Not a renderer: the page shows the files themselves with markdown-it.
/// </summary>
internal sealed partial class MarkdownOutline
{
    private readonly string[] _lines;
    private readonly bool[] _code;

    public MarkdownOutline(string? text)
    {
        _lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        _code = new bool[_lines.Length];
        string? fence = null;
        for (var i = 0; i < _lines.Length; i++)
        {
            var line = _lines[i].TrimStart();
            var mark = line.StartsWith("```", StringComparison.Ordinal) ? "```" : line.StartsWith("~~~", StringComparison.Ordinal) ? "~~~" : null;
            _code[i] = fence is not null || mark is not null;
            if (mark is not null)
            {
                fence = fence is null ? mark : fence == mark ? null : fence;
            }
        }

        var headings = new List<(int Level, string Title, int Line)>();
        for (var i = 0; i < _lines.Length; i++)
        {
            if (!_code[i] && Heading().Match(_lines[i]) is { Success: true } match)
            {
                headings.Add((match.Groups[1].Length, match.Groups[2].Value.Trim(), i));
            }
        }

        Sections = headings.Select((x, n) => new MarkdownSection(x.Level, x.Title, x.Line + 1,
            headings.Skip(n + 1).Where(y => y.Level <= x.Level).Select(y => y.Line).DefaultIfEmpty(_lines.Length).First())).ToList();
    }

    public IReadOnlyList<MarkdownSection> Sections { get; }

    public MarkdownSection Whole => new(0, string.Empty, 0, _lines.Length);

    /// <summary>The lines that are neither code nor a row of a table.</summary>
    public IEnumerable<string> Prose => _lines.Where((x, n) => !_code[n] && !IsRow(x));

    /// <summary>
    /// The first section with one of the names, a remark after the name allowed ("Scope Lock — part 2").
    /// A result that was replaced stays in the file under "Previous … (Superseded …)"; it does not count.
    /// </summary>
    public MarkdownSection? Section(params string[] titles) =>
        titles.Select(title => Sections.FirstOrDefault(x => x.Title.Equals(title, StringComparison.OrdinalIgnoreCase)) ?? Sections.FirstOrDefault(x => IsNamed(x.Title, title) && IsCurrent(x)))
            .FirstOrDefault(x => x is not null);

    /// <summary>False under a heading that says its content was replaced.</summary>
    public bool IsCurrent(MarkdownSection section) =>
        !Sections.Any(x => x.First <= section.First && x.End >= section.End
            && (x.Title.Contains("superseded", StringComparison.OrdinalIgnoreCase) || x.Title.StartsWith("Previous ", StringComparison.OrdinalIgnoreCase)));

    private static bool IsNamed(string title, string name) =>
        title.StartsWith(name, StringComparison.OrdinalIgnoreCase) && title.Length > name.Length && title[name.Length] == ' ' && title[(name.Length + 1)..].TrimStart().FirstOrDefault() is '-' or '–' or '—' or '(' or ':';

    /// <summary>The lines of a section that stand before its first sub-heading.</summary>
    public MarkdownSection Head(MarkdownSection section)
    {
        var end = section.First;
        while (end < section.End && (_code[end] || !Heading().IsMatch(_lines[end])))
        {
            end++;
        }

        return section with { End = end };
    }

    /// <summary>
    /// The tables of a section. Rows that stand alone further down, after a note or a blank line and
    /// without a header of their own, belong to the table before them when they have as many cells.
    /// </summary>
    public IReadOnlyList<MarkdownTable> Tables(MarkdownSection section)
    {
        var tables = new List<(IReadOnlyList<string> Header, List<MarkdownRow> Rows)>();
        for (var i = section.First; i < section.End; i++)
        {
            if (_code[i] || !IsRow(_lines[i]))
            {
                continue;
            }

            if (i + 1 < section.End && Separator().IsMatch(_lines[i + 1]))
            {
                tables.Add((Cells(_lines[i], 0).Select(Plain).ToList(), []));
                i++;
            }
            else if (tables.Count > 0 && tables[^1] is var (header, rows) && !Separator().IsMatch(_lines[i]))
            {
                var cells = Cells(_lines[i], header.Count);
                if (cells.Count == header.Count || IsRow(_lines[i - 1]))
                {
                    rows.Add(new MarkdownRow(cells, i + 1));
                }
            }
        }

        return tables.Select(x => new MarkdownTable(x.Header, x.Rows)).ToList();
    }

    /// <summary>"- Label: value" with the lines that belong to it. Labels lose their asterisks, values stay as written.</summary>
    public IReadOnlyList<DossierField> Fields(MarkdownSection section)
    {
        var fields = new List<DossierField>();
        string? name = null;
        var value = new StringBuilder();
        void Close()
        {
            if (name is not null)
            {
                fields.Add(new DossierField(name, value.ToString().Trim()));
            }

            name = null;
            value.Clear();
        }

        for (var i = section.First; i < section.End; i++)
        {
            var line = _lines[i];
            if (!_code[i] && Label().Match(line) is { Success: true } match)
            {
                Close();
                name = Plain(match.Groups[1].Value);
                value.Append(match.Groups[2].Value);
            }
            else if (!_code[i] && (IsRow(line) || Heading().IsMatch(line) || TopItem().IsMatch(line)))
            {
                Close();
            }
            else if (name is not null)
            {
                value.Append('\n').Append(line.Trim());
            }
        }

        Close();
        return fields;
    }

    public string Text(MarkdownSection section) => string.Join('\n', _lines[section.First..section.End]);

    /// <summary>
    /// The cells of a row. "\|" is a pipe of the text. A pipe inside `code` splits a cell in
    /// Markdown, but people and models write it anyway ("E080252|Mode=1"): when the row has more
    /// cells than its header, those pipes are taken as text.
    /// </summary>
    internal static IReadOnlyList<string> Cells(string line, int expected) => Spans(line, expected).Select(x => x.Text).ToList();

    /// <summary>The same cells with their place in the line, for changing one of them.</summary>
    internal static IReadOnlyList<MarkdownCell> Spans(string line, int expected)
    {
        var cells = Split(line, codeAware: false);
        if (expected > 0 && cells.Count > expected && Split(line, codeAware: true) is { } aware && aware.Count == expected)
        {
            return aware;
        }

        return cells;
    }

    /// <summary>Without the asterisks and the code marks around a whole text.</summary>
    internal static string Plain(string text)
    {
        var plain = text.Replace("**", string.Empty).Trim();
        return plain.Length > 2 && plain[0] == '`' && plain[^1] == '`' && plain.IndexOf('`', 1) == plain.Length - 1 ? plain[1..^1].Trim() : plain;
    }

    private static List<MarkdownCell> Split(string line, bool codeAware)
    {
        var text = line.TrimEnd();
        var first = text.Length - text.TrimStart().Length;
        if (first < text.Length && text[first] == '|')
        {
            first++;
        }

        var cells = new List<MarkdownCell>();
        var cell = new StringBuilder();
        var code = false;
        for (var i = first; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '|')
            {
                cell.Append('|');
                i++;
                continue;
            }

            if (text[i] == '`')
            {
                code = !code;
            }

            if (text[i] == '|' && !(codeAware && code))
            {
                cells.Add(new MarkdownCell(first, i - first, cell.ToString().Trim()));
                cell.Clear();
                first = i + 1;
                continue;
            }

            cell.Append(text[i]);
        }

        if (cell.ToString().Trim().Length > 0)
        {
            cells.Add(new MarkdownCell(first, text.Length - first, cell.ToString().Trim()));
        }

        return cells;
    }

    private static bool IsRow(string line) => line.TrimStart().StartsWith('|');

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*\|?[\s:|-]*-[\s:|-]*\|[\s:|-]*$")]
    private static partial Regex Separator();

    // The remark in brackets may hold a path with a colon: "- Actual changed files (`D:\\Gitlab\\edu`): …".
    [GeneratedRegex(@"^[-*]\s+(\**[^:`|(]{2,80}?(?:\([^)]*\))?\**)\s*:\**(?:\s+(.*))?$")]
    private static partial Regex Label();

    [GeneratedRegex(@"^[-*]\s")]
    private static partial Regex TopItem();
}
