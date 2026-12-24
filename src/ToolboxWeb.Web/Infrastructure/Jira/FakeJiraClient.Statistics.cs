using System.Globalization;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Sample data for Statistics: a made-up year of work, the same on every run of the same day. Most
// hours are written down the evening after, and work is closed when they are, as people do.
public sealed partial class FakeJiraClient
{
    private const string MaintCategory = "EMS.MAINT";

    private static readonly (string Project, string Category)[] StatProjects =
    [
        ("VLUM", MaintCategory), ("NTTM", MaintCategory), ("HIUM", MaintCategory), ("DNTUM", MaintCategory),
        ("HITUM", MaintCategory), ("HUFI", "EMS.CR"), ("GDUM", MaintCategory), ("MAINTDEPT", "DEPARTMENT")
    ];

    private static readonly string[] StatTypes =
        ["Developing", "Developing", "Supporting", "Developing", "Release / Deploy", "Developing", "Fixing bug", "Developing", "", "Developing", "Verify Bug"];

    private static readonly string[] StatTitles =
    [
        "Bổ sung cột dữ liệu trong danh sách sinh viên", "Hiệu chỉnh biểu mẫu in bảng điểm", "Hỗ trợ kiểm tra lỗi đăng ký học phần",
        "Bổ sung điều kiện lọc ở màn hình tra cứu", "Release Hrm, Edu, Egov, Sv", "Hiệu chỉnh công thức tính điểm rèn luyện",
        "Kiểm tra lỗi trùng lịch phòng học", "Bổ sung chức năng nhập từ Excel"
    ];

    private readonly Dictionary<int, Dictionary<string, (JiraStatIssue Issue, int Subtasks)>> _statYears = [];

    public Task<List<JiraStatRef>> GetStatRefsAsync(string jql, bool withSubtaskCount, CancellationToken cancellationToken = default)
    {
        var year = int.Parse(YearInJql().Match(jql).Groups[1].Value, CultureInfo.InvariantCulture);
        return Task.FromResult(StatYear(year).Values
            .Where(x => x.Issue.Subtask != withSubtaskCount)
            .Select(x => new JiraStatRef(x.Issue.Key, x.Issue.Updated, x.Subtasks))
            .ToList());
    }

    public Task<List<JiraStatIssue>> GetStatIssuesAsync(
        IReadOnlyList<string> issueKeys, string me, IReadOnlySet<string> doneStatusIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(_statYears.Values
            .SelectMany(x => x)
            .Where(x => issueKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase))
            .Select(x => x.Value.Issue)
            .ToList());

    private Dictionary<string, (JiraStatIssue Issue, int Subtasks)> StatYear(int year)
    {
        lock (_statYears)
        {
            if (!_statYears.TryGetValue(year, out var known))
            {
                _statYears[year] = known = BuildStatYear(year);
            }

            return known;
        }
    }

    private static Dictionary<string, (JiraStatIssue Issue, int Subtasks)> BuildStatYear(int year)
    {
        var today = AppClock.Today;
        var issues = new Dictionary<string, (JiraStatIssue Issue, int Subtasks)>(StringComparer.OrdinalIgnoreCase);
        var number = (year - 2000) * 1000;

        void Add(int at, DateTime created, DateTime? due, string status, decimal estimate, List<JiraStatLog> logs, List<JiraStatMove> moves, string type = "Sub-task", int subtasks = 0)
        {
            var (project, category) = StatProjects[at % StatProjects.Length];
            var key = project + "-" + (++number).ToString(CultureInfo.InvariantCulture);
            var meeting = project == "MAINTDEPT";
            issues[key] = (new JiraStatIssue
            {
                Key = key,
                Summary = "[" + project.TrimEnd('M') + "] " + (meeting ? "Họp trao đổi công việc" : StatTitles[at % StatTitles.Length]),
                Project = project,
                Category = category,
                Type = type,
                Subtask = type == "Sub-task",
                SubTaskType = type != "Sub-task" ? string.Empty : meeting ? "Meeting" : StatTypes[at % StatTypes.Length],
                Status = status,
                StatusCategory = CategoryOf(status),
                Mine = true,
                Created = created,
                Due = due,
                EstimateSeconds = (long)(estimate * 3600m),
                SpentSeconds = logs.Sum(x => x.Seconds),
                Updated = key,
                Logs = logs,
                Moves = moves
            }, subtasks);
        }

        static JiraStatMove Step(DateTime at, string from, string to) => new(at, from, to, CategoryOf(from) == "done", CategoryOf(to) == "done");

        // Two or three subtasks on every working day.
        var at = 0;
        for (var day = new DateTime(year, 1, 1); day <= today && day.Year == year; day = day.AddDays(1))
        {
            // Two days off a year, which no working calendar knows about.
            if (!JiraDashboardMetrics.IsWorkingDay(day) || day is { Month: 4, Day: 30 } or { Month: 9, Day: 2 })
            {
                continue;
            }

            var parts = (day.DayOfYear % 3) switch { 0 => new[] { 4m, 4m }, 1 => [3m, 3m, 2m], _ => [5m, day.DayOfYear % 17 == 0 ? 1m : 3m] };
            var start = day.AddHours(8);
            foreach (var hours in parts)
            {
                at++;
                var written = (at % 20) switch
                {
                    < 5 => day.AddHours(17).AddMinutes(at % 50),
                    < 19 => day.AddDays(1).AddHours(18).AddMinutes(at % 50),
                    _ => day.AddDays(5).AddHours(9)
                };
                if (written <= AppClock.Now)
                {
                    var due = (at % 13) switch { 0 => (DateTime?)null, 5 => day.AddDays(-1), 7 => day.AddDays(3), _ => day };
                    var estimate = (at % 11) switch { 0 => 0m, 3 => hours + 1m, 8 => hours - 0.5m, _ => hours };
                    var moves = new List<JiraStatMove> { Step(start, "To Do", "In Progress"), Step(written, "In Progress", "Done") };
                    if (at % 90 == 0)
                    {
                        // Opened again after two days, and closed the day after that.
                        moves.Add(Step(written.AddDays(2), "Done", "In Progress"));
                        moves.Add(Step(written.AddDays(3), "In Progress", "Done"));
                    }

                    Add(at, day.AddDays(-(at % 4)).AddHours(7), due, at % 110 == 0 ? "Cancelled" : "Done", estimate,
                        [new JiraStatLog(start, written, (long)(hours * 3600m))], moves);
                }

                start = start.AddHours((double)hours);
            }
        }

        if (year == today.Year)
        {
            // Open work: without a date, late, still to come, and waiting.
            for (var i = 0; i < 9; i++)
            {
                Add(i * 2, today.AddDays(-i - 1).AddHours(9), null, "To Do", 0m, [], []);
            }

            for (var i = 0; i < 4; i++)
            {
                Add(i, today.AddDays(-12 - i).AddHours(9), today.AddDays(-1 - i * 2), "In Progress", 4m, [], [Step(today.AddDays(-3).AddHours(8), "To Do", "In Progress")]);
            }

            for (var i = 0; i < 6; i++)
            {
                Add(i, today.AddDays(-2).AddHours(9), today.AddDays(i), "To Do", 3m, [], []);
            }

            Add(1, today.AddDays(-20).AddHours(9), today.AddDays(-9), "Pending", 2m, [], []);

            // Stories: one of its own, one sent back by testing, and one whose subtasks count instead.
            Add(2, today.AddDays(-5).AddHours(9), null, "In Analysis", 0m, [], [], "Story");
            var back = today.AddDays(-2).AddHours(10);
            Add(3, back.AddDays(-10), today.AddDays(1), "In Developing", 0m, [], [Step(back.AddDays(-1), "Ready To Test", "In Testing"), Step(back, "In Testing", "In Developing")], "Story");
            Add(4, today.AddDays(-9).AddHours(9), today.AddDays(-4), "In Developing", 0m, [], [], "Story", subtasks: 2);
        }

        return issues;
    }

    [GeneratedRegex(@"""(\d{4})-01-01""")]
    private static partial Regex YearInJql();
}
