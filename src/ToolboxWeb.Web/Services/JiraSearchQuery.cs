using System.Globalization;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Turns the search box and the filters of the Issue search page into JQL. Every value goes in as a
/// quoted literal, so nothing typed there can change the query. JQL a person wrote is sent as it is.
/// </summary>
public static partial class JiraSearchQuery
{
    public const string Me = "currentUser()";
    public const string Nobody = "EMPTY";

    /// <summary>The most values one filter takes; the page offers fewer.</summary>
    public const int MaxValues = 100;
    private const int MaxKeys = 100;
    private const int MaxTextLength = 200;

    /// <param name="ByKey">The text held keys only: the other filters are left out, or a key typed in full would often find nothing.</param>
    public sealed record Query(string Jql, bool ByKey);

    /// <summary>The query, or null when nothing was asked for.</summary>
    public static Query? Build(JiraIssueSearchRequest request, DateTime today)
    {
        if (request.Advanced)
        {
            var own = request.Jql?.Trim();
            return string.IsNullOrEmpty(own) ? null : new Query(own, false);
        }

        var text = (request.Text ?? string.Empty).Trim();
        var keys = KeysOf(text, request.Projects);
        if (keys.Count > 0)
        {
            return new Query($"key in ({string.Join(", ", keys)}) ORDER BY key ASC", true);
        }

        var parts = new List<string>();
        AddList(parts, "project", request.Projects);
        AddText(parts, text);
        AddList(parts, "status", request.Statuses);
        AddPeople(parts, "assignee", request.Assignees);
        AddPeople(parts, "reporter", request.Reporters);
        AddList(parts, "issuetype", request.Types);
        AddList(parts, "\"Sub-task Type\"", request.SubTaskTypes);
        if (request.State is "open" or "done")
        {
            parts.Add(request.State == "open" ? "statusCategory != Done" : "statusCategory = Done");
        }

        AddDue(parts, request, today.Date);
        if (request.UpdatedDays is > 0 and <= 3650)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"updated >= -{request.UpdatedDays}d"));
        }

        return parts.Count == 0
            ? null
            : new Query(string.Join(" AND ", parts) + (request.Due is null or "" or "none" ? " ORDER BY updated DESC" : " ORDER BY due ASC, updated DESC"), false);
    }

    /// <summary>
    /// Issue keys when the text is nothing but keys ("ABC-12, ABC-15"), upper case and each once.
    /// A bare number counts as one in the chosen projects.
    /// </summary>
    public static List<string> KeysOf(string text, IReadOnlyList<string> projects)
    {
        var words = text.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        if (words.All(x => IssueKey().IsMatch(x)))
        {
            return words.Select(x => x.ToUpperInvariant()).Distinct().Take(MaxKeys).ToList();
        }

        return words.All(x => IssueNumber().IsMatch(x)) && projects.Count > 0 && projects.All(x => ProjectKey().IsMatch(x))
            ? projects.SelectMany(p => words.Select(n => p.ToUpperInvariant() + "-" + n)).Distinct().Take(MaxKeys).ToList()
            : [];
    }

    // Jira's text search reads + - & | ! ( ) { } [ ] ^ ~ * ? \ / : as operators, and titles here are
    // full of brackets: they become spaces. The last word also finds longer ones ("đăng k" → "đăng ký").
    private static void AddText(List<string> parts, string text)
    {
        var phrase = text.Length > 2 && text[0] == '"' && text[^1] == '"';
        var words = string.Join(' ', Operators().Replace(text, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (words.Length > MaxTextLength)
        {
            words = words[..MaxTextLength].TrimEnd();
        }

        if (words.Length == 0)
        {
            return;
        }

        parts.Add(phrase ? $"text ~ \"\\\"{words}\\\"\"" : $"(summary ~ {Quote(words + "*")} OR text ~ {Quote(words)})");
    }

    private static void AddList(List<string> parts, string field, IReadOnlyList<string> values)
    {
        var own = Clean(values);
        if (own.Count > 0)
        {
            parts.Add(own.Count == 1 ? $"{field} = {Quote(own[0])}" : $"{field} in ({string.Join(", ", own.Select(Quote))})");
        }
    }

    private static void AddPeople(List<string> parts, string field, IReadOnlyList<string> values)
    {
        var own = Clean(values);
        var people = own.Where(x => x != Nobody).Select(x => x == Me ? Me : Quote(x)).ToList();
        var either = new List<string>();
        if (people.Count > 0)
        {
            either.Add(people.Count == 1 ? $"{field} = {people[0]}" : $"{field} in ({string.Join(", ", people)})");
        }

        if (own.Contains(Nobody))
        {
            either.Add($"{field} is EMPTY");
        }

        if (either.Count > 0)
        {
            parts.Add(either.Count == 1 ? either[0] : $"({string.Join(" OR ", either)})");
        }
    }

    private static void AddDue(List<string> parts, JiraIssueSearchRequest request, DateTime today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        switch (request.Due)
        {
            case "overdue":
                parts.Add($"due < {Day(today)}");
                // A finished issue is not late any more.
                if (request.State is not ("open" or "done"))
                {
                    parts.Add("statusCategory != Done");
                }

                break;
            case "today":
                parts.Add($"due = {Day(today)}");
                break;
            case "week":
                parts.Add($"due >= {Day(monday)} AND due <= {Day(monday.AddDays(6))}");
                break;
            case "nextweek":
                parts.Add($"due >= {Day(monday.AddDays(7))} AND due <= {Day(monday.AddDays(13))}");
                break;
            case "none":
                parts.Add("due is EMPTY");
                break;
            case "range":
                if (DayOf(request.DueFrom) is { } from)
                {
                    parts.Add($"due >= {Day(from)}");
                }

                if (DayOf(request.DueTo) is { } to)
                {
                    parts.Add($"due <= {Day(to)}");
                }

                break;
        }
    }

    public static DateTime? DayOf(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string Day(DateTime day) => "\"" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "\"";

    private static List<string> Clean(IReadOnlyList<string> values) =>
        values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).Take(MaxValues).ToList();

    /// <summary>A JQL string literal: quotes and backslashes in the value are escaped.</summary>
    public static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*-\d{1,10}$")]
    private static partial Regex IssueKey();

    [GeneratedRegex(@"^\d{1,10}$")]
    private static partial Regex IssueNumber();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex ProjectKey();

    [GeneratedRegex("[+\\-&|!(){}\\[\\]^~*?\\\\/:\"']")]
    private static partial Regex Operators();
}
