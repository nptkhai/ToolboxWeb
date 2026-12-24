using System.Globalization;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Services;

/// <summary>A day, an ISO week, a month or a year of the period picker (Views/Jira/_JiraPeriodPicker.cshtml).</summary>
/// <param name="Type">"day", "week", "month" or "year".</param>
/// <param name="Start">First day.</param>
/// <param name="End">Last day, included.</param>
/// <param name="Value">As the picker and the address write it: 2026-12-25, 2026-W52, 2026-12, 2026.</param>
public sealed partial record JiraPeriod(string Type, DateTime Start, DateTime End, string Value)
{
    /// <summary>The calendar years the period touches (a week can touch two).</summary>
    public IReadOnlyList<int> Years => Start.Year == End.Year ? [Start.Year] : [Start.Year, End.Year];

    public bool Contains(DateTime moment) => moment.Date >= Start && moment.Date <= End;

    /// <summary>The period asked for; the current one when the value is missing or cannot be read.</summary>
    public static JiraPeriod Resolve(string? type, string? value, DateTime today)
    {
        var text = value?.Trim() ?? string.Empty;
        switch (type?.Trim().ToLowerInvariant())
        {
            case "day":
                return Day(DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.Date : today.Date);
            case "month":
                return Month(DateTime.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : today);
            case "year":
                return Year(int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 2000 and <= 2100 ? year : today.Year);
            default:
                var match = IsoWeek().Match(text);
                if (match.Success)
                {
                    var weekYear = int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture);
                    var week = int.Parse(match.Groups["week"].Value, CultureInfo.InvariantCulture);
                    if (weekYear is >= 2000 and <= 2100 && week >= 1 && week <= ISOWeek.GetWeeksInYear(weekYear))
                    {
                        return Week(ISOWeek.ToDateTime(weekYear, week, DayOfWeek.Monday));
                    }
                }

                return Week(ISOWeek.ToDateTime(ISOWeek.GetYear(today), ISOWeek.GetWeekOfYear(today), DayOfWeek.Monday));
        }
    }

    /// <summary>
    /// The period before this one. While this one still runs, only as much of the earlier one as
    /// has passed of this one, so 1–25 December is compared with 1–25 November and not with all of it.
    /// </summary>
    public JiraPeriod Before(DateTime today)
    {
        var before = Type switch
        {
            "day" => Day(Start.AddDays(-1)),
            "month" => Month(Start.AddMonths(-1)),
            "year" => Year(Start.Year - 1),
            _ => Week(Start.AddDays(-7))
        };
        if (!Contains(today))
        {
            return before;
        }

        var end = before.Start.AddDays((today.Date - Start).Days);
        return end < before.End ? before with { End = end } : before;
    }

    public static JiraPeriod Year(int year) =>
        new("year", new DateTime(year, 1, 1), new DateTime(year, 12, 31), year.ToString(CultureInfo.InvariantCulture));

    private static JiraPeriod Day(DateTime day) => new("day", day, day, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static JiraPeriod Month(DateTime day)
    {
        var start = new DateTime(day.Year, day.Month, 1);
        return new("month", start, start.AddMonths(1).AddDays(-1), start.ToString("yyyy-MM", CultureInfo.InvariantCulture));
    }

    private static JiraPeriod Week(DateTime monday) =>
        new("week", monday.Date, monday.Date.AddDays(6), string.Create(CultureInfo.InvariantCulture, $"{ISOWeek.GetYear(monday)}-W{ISOWeek.GetWeekOfYear(monday):00}"));

    [GeneratedRegex(@"^(?<year>\d{4})-W(?<week>\d{2})$")]
    private static partial Regex IsoWeek();
}
