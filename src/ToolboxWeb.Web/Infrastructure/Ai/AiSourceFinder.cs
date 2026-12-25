using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <param name="Path">Relative to the chosen folder, with forward slashes.</param>
public sealed record AiSourcePiece(string Path, int FirstLine, int LastLine, int LineCount, string Text);

/// <param name="Partial">The folder was too large to look through completely.</param>
public sealed record AiSourceFound(IReadOnlyList<AiSourcePiece> Pieces, bool Partial);

/// <summary>
/// Picks a few pieces of source code that a piece of work probably touches, by its words. Toolkit
/// looks and the person sees the pieces before they are sent; the model itself gets no way to read
/// files (Codex's sandbox on Windows cannot keep reading to one folder). Only files with program
/// code are read, never settings files, where passwords live.
/// Tests: tests/ToolboxWeb.Tests/AiSourceFinderTests.cs.
/// </summary>
public static partial class AiSourceFinder
{
    public const int MaxPieces = 6;
    public const int MaxText = 12000;
    private const int PieceLines = 30;
    private const int MaxLine = 200;
    private const int MaxFiles = 40_000;
    private const long MaxFileSize = 300_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".cshtml", ".razor", ".vb", ".aspx", ".ascx", ".sql", ".ts", ".tsx", ".js", ".jsx", ".vue", ".html", ".css", ".scss",
        ".java", ".kt", ".py", ".php", ".go", ".rs", ".rb", ".swift", ".dart"
    };

    // Made by tools or by others: large, and not what a person changes.
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bower_components", "bin", "obj", "dist", "build", "out", "publish", "artifacts", "packages", "vendor", "coverage", "target",
        "tmp", "temp", "logs", "uploads", "Migrations"
    };

    private static readonly char[] PlainLetters = BuildPlainLetters();

    private sealed record Term(string Text, double Weight);

    private sealed record Hit(string Path, int[] Lines, bool[] InPath);

    /// <param name="title">The names of the work: their words are looked for.</param>
    /// <param name="body">The description: only names of code in it are looked for.</param>
    public static AiSourceFound Find(string folder, string title, string body, CancellationToken cancellationToken)
    {
        var terms = Terms(title, body);
        if (terms.Count == 0)
        {
            return new AiSourceFound([], false);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        var files = new List<string>();
        var partial = false;
        foreach (var file in Files(folder))
        {
            if (files.Count == MaxFiles || limit.IsCancellationRequested)
            {
                partial = true;
                break;
            }

            files.Add(file);
        }

        var hits = new ConcurrentBag<Hit>();
        var any = SearchValues.Create(terms.Select(x => x.Text).ToArray(), StringComparison.Ordinal);
        var read = 0;
        try
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = limit.Token }, file =>
            {
                if (Look(folder, file, terms, any) is { } hit)
                {
                    hits.Add(hit);
                }

                Interlocked.Increment(ref read);
            });
        }
        catch (OperationCanceledException)
        {
            partial = true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new AiSourceFound(Pieces(folder, terms, hits, read), partial);
    }

    private static List<AiSourcePiece> Pieces(string folder, IReadOnlyList<Term> terms, IReadOnlyCollection<Hit> hits, int fileCount)
    {
        // A word that is everywhere says nothing about where the work is.
        var values = terms.Select((term, i) =>
        {
            var found = hits.Count(x => x.Lines[i] > 0 || x.InPath[i]);
            return found == 0 || found > Math.Max(20, fileCount / 5) ? 0 : term.Weight * Math.Log(1 + (double)fileCount / found);
        }).ToArray();
        var ranked = hits
            .Select(x => (x.Path, Score: values.Select((value, i) => value * (Math.Min(x.Lines[i], 3) / 3.0 + (x.InPath[i] ? 1.5 : 0))).Sum()))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPieces)
            .ToList();
        var pieces = new List<AiSourcePiece>();
        var room = MaxText;
        foreach (var (path, score) in ranked.Where(x => x.Score >= ranked[0].Score / 4))
        {
            if (Text(Path.Combine(folder, path))?.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n') is not { } lines)
            {
                continue;
            }

            var first = BestWindow(lines, terms, values);
            var last = Math.Min(first + PieceLines, lines.Length);
            var text = string.Join('\n', lines[first..last].Select(x => x.Length > MaxLine ? x[..MaxLine] + "…" : x.TrimEnd())).Trim('\n');
            if (text.Length > room)
            {
                break;
            }

            room -= text.Length;
            pieces.Add(new AiSourcePiece(path.Replace('\\', '/'), first + 1, last, lines.Length, text));
        }

        return pieces;
    }

    private static int BestWindow(string[] lines, IReadOnlyList<Term> terms, double[] values)
    {
        var plain = lines.Select(x => Plain(x)).ToArray();
        var best = 0;
        var bestValue = 0.0;
        for (var first = 0; first < lines.Length; first += PieceLines / 3)
        {
            var window = plain.AsSpan(first, Math.Min(PieceLines, lines.Length - first));
            var value = 0.0;
            for (var i = 0; i < terms.Count; i++)
            {
                if (values[i] > 0 && Contains(window, terms[i].Text))
                {
                    value += values[i];
                }
            }

            if (value > bestValue)
            {
                (best, bestValue) = (first, value);
            }
        }

        return best;
    }

    private static bool Contains(ReadOnlySpan<string> lines, string text)
    {
        foreach (var line in lines)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static Hit? Look(string folder, string file, IReadOnlyList<Term> terms, SearchValues<string> any)
    {
        if (Text(file) is not { } text)
        {
            return null;
        }

        var path = Path.GetRelativePath(folder, file);
        var plainPath = Plain(path);
        var inPath = terms.Select(x => plainPath.Contains(x.Text, StringComparison.Ordinal)).ToArray();
        var counts = new int[terms.Count];
        // Most files have none of the words: one look at the whole text settles those.
        if (Plain(text).AsSpan().ContainsAny(any))
        {
            foreach (var line in text.AsSpan().EnumerateLines())
            {
                var plain = Plain(line);
                if (!plain.AsSpan().ContainsAny(any))
                {
                    continue;
                }

                for (var i = 0; i < counts.Length; i++)
                {
                    if (plain.Contains(terms[i].Text, StringComparison.Ordinal))
                    {
                        counts[i]++;
                    }
                }
            }
        }

        return counts.Any(x => x > 0) || inPath.Any(x => x) ? new Hit(path, counts, inPath) : null;
    }

    private static string? Text(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Files(string root)
    {
        // Links are not followed: they can lead out of the folder, or in circles.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
        var waiting = new Stack<DirectoryInfo>();
        waiting.Push(new DirectoryInfo(root));
        while (waiting.TryPop(out var folder))
        {
            foreach (var file in folder.EnumerateFiles("*", options))
            {
                if (Extensions.Contains(file.Extension) && file.Length <= MaxFileSize && !Generated().IsMatch(file.Name))
                {
                    yield return file.FullName;
                }
            }

            foreach (var child in folder.EnumerateDirectories("*", options))
            {
                if (!child.Name.StartsWith('.') && !SkippedFolders.Contains(child.Name) && !(child.Name == "lib" && folder.Name == "wwwroot"))
                {
                    waiting.Push(child);
                }
            }
        }
    }

    /// <summary>What to look for, written as <see cref="Plain"/> writes the code: "Lớp học" is found in LopHoc, lop_hoc and "lớp học".</summary>
    private static List<Term> Terms(string title, string body)
    {
        var terms = new Dictionary<string, double>(StringComparer.Ordinal);
        void Add(string text, double weight)
        {
            var plain = Plain(text);
            if (plain.Length >= 5)
            {
                terms[plain] = Math.Max(weight, terms.GetValueOrDefault(plain));
            }
        }

        foreach (Match name in CodeName().Matches(title + "\n" + body))
        {
            Add(name.Value, 4);
        }

        foreach (var phrase in title.Split(['\n', '.', ',', ';', ':', '(', ')', '[', ']', '-', '–', '/', '"'], StringSplitOptions.RemoveEmptyEntries))
        {
            var words = Word().Matches(phrase).Select(x => x.Value).ToList();
            for (var i = 0; i < words.Count; i++)
            {
                // Two syllables make most Vietnamese words; one alone is in every file.
                if (i + 1 < words.Count)
                {
                    Add(words[i] + words[i + 1], 2);
                }

                if (i + 2 < words.Count)
                {
                    Add(words[i] + words[i + 1] + words[i + 2], 3);
                }

                if (words[i].All(char.IsAscii))
                {
                    Add(words[i], 1);
                }
            }
        }

        return terms.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(60).Select(x => new Term(x.Key, x.Value)).ToList();
    }

    /// <summary>Lower-case letters and digits only, without accents.</summary>
    internal static string Plain(ReadOnlySpan<char> text)
    {
        var buffer = ArrayPool<char>.Shared.Rent(text.Length);
        var length = 0;
        foreach (var ch in text)
        {
            if (ch < PlainLetters.Length && PlainLetters[ch] is var plain and not '\0')
            {
                buffer[length++] = plain;
            }
        }

        var result = new string(buffer, 0, length);
        ArrayPool<char>.Shared.Return(buffer);
        return result;
    }

    // Latin letters with their accents taken off, Vietnamese among them; a loose accent mark has no letter.
    private static char[] BuildPlainLetters()
    {
        var map = new char[0x1F00];
        for (var i = 0; i < map.Length; i++)
        {
            var ch = (char)i;
            var letter = ch is 'đ' or 'Đ' ? 'd' : ch.ToString().Normalize(NormalizationForm.FormD)[0];
            map[i] = char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : '\0';
        }

        return map;
    }

    // sp_GetHocVien, HocVienController, tblLop2: letters with a case change, an underscore or a digit inside.
    [GeneratedRegex(@"\b(?=\w*(?:[a-z][A-Z]|[A-Za-z]_|_[A-Za-z]|[A-Za-z]{3}\d))[A-Za-z_][A-Za-z0-9_]{4,}\b")]
    private static partial Regex CodeName();

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\.(?:min|bundle|designer|generated|g|g\.i)\.\w+$", RegexOptions.IgnoreCase)]
    private static partial Regex Generated();
}
