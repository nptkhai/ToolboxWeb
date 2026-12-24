using System.Globalization;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Hours, work logs and working days as every Jira screen counts them. Pure functions; the figures
/// of Statistics are in <see cref="JiraStatistics"/>.
/// </summary>
public static partial class JiraDashboardMetrics
{
    /// <summary>Default working day; the real value comes from Jira (<see cref="JiraRules.HoursPerDay"/>).</summary>
    public const decimal HoursPerWorkingDay = JiraRules.DefaultHoursPerDay;

    /// <summary>
    /// The day a worklog counts for, in the app time zone. The client already converts Jira's UTC
    /// times to the app time zone (no kind); a value with a kind is converted here.
    /// </summary>
    public static DateTime WorklogDay(WorklogEntry worklog)
    {
        return worklog.Started.Kind == DateTimeKind.Unspecified
            ? worklog.Started.Date
            : worklog.Started.ToAppTime().Date;
    }

    /// <summary>Worklogs by the signed-in user (or without an author) inside the range.</summary>
    public static IEnumerable<WorklogEntry> OwnWorklogs(
        IEnumerable<WorklogEntry>? worklogs,
        DateTime rangeStart,
        DateTime rangeEnd,
        string currentUsername)
    {
        var user = currentUsername?.Trim() ?? string.Empty;
        return (worklogs ?? [])
            .Where(x => x.Started != DateTime.MinValue)
            .Where(x =>
            {
                var day = WorklogDay(x);
                return day >= rangeStart.Date && day <= rangeEnd.Date;
            })
            .Where(x => string.IsNullOrWhiteSpace(user)
                || string.IsNullOrWhiteSpace(x.AuthorName)
                || string.Equals(x.AuthorName.Trim(), user, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Hours the signed-in user logged on these issues inside the range.</summary>
    public static decimal LoggedHours(IEnumerable<JiraIssue> issues, DateTime rangeStart, DateTime rangeEnd, string currentUsername, JiraRules? rules = null)
    {
        var r = rules ?? JiraRules.Default;
        return issues
            .SelectMany(issue => OwnWorklogs(issue.Worklogs, rangeStart, rangeEnd, currentUsername))
            .Sum(r.Hours);
    }

    /// <summary>
    /// Jira time text ("1h 30m", "0.25d", "1,5h") in hours. Only a fallback: Jira also sends the
    /// value in seconds, which <see cref="JiraRules"/> prefers. A week is five days.
    /// </summary>
    public static decimal ParseHours(string? value, decimal hoursPerDay = HoursPerWorkingDay)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        var total = 0m;
        foreach (Match match in JiraDuration().Matches(value))
        {
            if (!decimal.TryParse(match.Groups["amount"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            {
                continue;
            }

            total += match.Groups["unit"].Value.ToLowerInvariant() switch
            {
                "w" => amount * 5 * hoursPerDay,
                "d" => amount * hoursPerDay,
                "h" => amount,
                "m" => amount / 60m,
                _ => 0m
            };
        }

        return total;
    }

    public static int DaysOverdue(DateTime? dueDate, bool isDone, DateTime today)
    {
        return !isDone && dueDate.HasValue && dueDate.Value.Date < today
            ? (today - dueDate.Value.Date).Days
            : 0;
    }

    public static bool IsWorkingDay(DateTime day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    [GeneratedRegex(@"(?<amount>\d+(?:[.,]\d+)?)\s*(?<unit>[wdhm])", RegexOptions.IgnoreCase)]
    private static partial Regex JiraDuration();
}
