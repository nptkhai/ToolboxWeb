using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>
/// The choices behind the Jira features that need no Jira and no AI: which finished work resembles
/// a new one, and how good estimates were. Tests: tests/ToolboxWeb.Tests/AiJiraTests.cs.
/// </summary>
public static partial class AiJiraRules
{
    public const int MaxSimilar = 8;

    /// <summary>Fewer subtasks than this say nothing about how good the suggestions are.</summary>
    public const int MinTrial = 10;
    public const int TrialSize = 20;

    /// <summary>Work with logged time, the most alike first; same project counts a little, then the newest.</summary>
    public static List<JiraWorkIssue> Similar(string title, string project, IEnumerable<JiraWorkIssue> finished)
    {
        var words = Words(title);
        return finished
            .Where(x => x.SpentSeconds is > 0)
            .Select(x => (Issue: x, Score: Likeness(words, Words(x.Summary)) + (string.Equals(x.Project, project, StringComparison.OrdinalIgnoreCase) ? 0.15 : 0)))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Issue.Updated)
            .Take(MaxSimilar)
            .Select(x => x.Issue)
            .ToList();
    }

    /// <summary>Shared words out of all words, 0 to 1. Accents and case do not count.</summary>
    internal static double Likeness(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var shared = a.Count(b.Contains);
        return (double)shared / (a.Count + b.Count - shared);
    }

    internal static HashSet<string> Words(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(ch is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(ch));
            }
        }

        return NotWord().Split(plain.ToString()).Where(x => x.Length > 1).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Hours of an estimate as Jira writes it ("1d 2h"), or null when it is none.</summary>
    public static decimal? HoursOf(string? estimate, decimal hoursPerDay)
    {
        var text = (estimate ?? string.Empty).Trim().ToLowerInvariant();
        if (text.Length is 0 or > 40 || !Written().IsMatch(text))
        {
            return null;
        }

        return Math.Round(Part().Matches(text).Sum(m => decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value switch
        {
            "w" => 5 * hoursPerDay,
            "d" => hoursPerDay,
            "h" => 1m,
            _ => 1m / 60
        }), 2);
    }

    /// <summary>How far each side was from the logged time, on average, in hours.</summary>
    /// <param name="rows">The person's estimate, the AI's, and the logged hours.</param>
    public static (decimal Mine, decimal Ai, int Same, bool Passed) Judge(IReadOnlyCollection<(decimal Mine, decimal Ai, decimal Logged)> rows)
    {
        if (rows.Count == 0)
        {
            return (0, 0, 0, false);
        }

        var mine = rows.Average(x => Math.Abs(x.Mine - x.Logged));
        var ai = rows.Average(x => Math.Abs(x.Ai - x.Logged));
        // The log dialog starts from the estimate, so many logs simply repeat it: the page says how many.
        var same = rows.Count(x => Math.Abs(x.Mine - x.Logged) < 0.01m);
        return (Math.Round(mine, 2), Math.Round(ai, 2), same, rows.Count >= MinTrial && ai <= mine);
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NotWord();

    [GeneratedRegex(@"^(\d{1,4}(\.\d{1,2})?[wdhm]\s*)+$")]
    private static partial Regex Written();

    [GeneratedRegex(@"(\d{1,4}(?:\.\d{1,2})?)([wdhm])")]
    private static partial Regex Part();
}
