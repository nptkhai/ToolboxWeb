using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Sample data for the Requests screen (Jira__UseFakeData=true): parents and subtasks that fill
// each of its tabs, with the status history that tells a parent that came back after testing.
public sealed partial class FakeJiraClient
{
    private delegate string AddSample(string project, string typeId, string status, string summary, string priority, double hours, int? due, bool mine = true, string parent = "");

    // Issue key → its status changes; the other subtasks get a plain history from their status.
    private readonly Dictionary<string, List<JiraStatusMove>> _histories = new(StringComparer.OrdinalIgnoreCase);

    private void AddRequestSamples(List<JiraWorkIssue> issues, AddSample add)
    {
        const string Bug = "10102";
        const string Sub = "10101";

        void History(string key, params (double DaysAgo, string From, string To)[] moves) =>
            _histories[key] = moves.Select(x => Move(x.DaysAgo, x.From, x.To)).ToList();

        // Reopened: tested, then sent back after the subtask was done.
        var back = add("VLUM", Bug, "In Developing", "[VLU] Sai học phí khi sinh viên đổi lớp", "Highest", 0, 1);
        var backDone = add("VLUM", Sub, "Done", "[VLU] Sai học phí khi sinh viên đổi lớp", "Highest", 4, -4, parent: back);
        History(back, (7, "Review Code", "Ready To Test"), (6, "Ready To Test", "In Testing"), (1.2, "In Testing", "In Developing"));
        History(backDone, (9, "To Do", "In Progress"), (7.5, "In Progress", "Done"));

        // Sent back too, but a new subtask was already made for it.
        var again = add("HUFI", Bug, "Reopened", "[HUFI] Trùng mã biên lai khi thu nhiều đợt", "High", 0, 2);
        var againDone = add("HUFI", Sub, "Done", "[HUFI] Trùng mã biên lai khi thu nhiều đợt", "High", 3, -6, parent: again);
        var againNew = add("HUFI", Sub, "To Do", "[HUFI] Xử lý lại: trùng mã biên lai", "High", 2, 0, parent: again);
        History(again, (8, "Review Code", "Ready To Test"), (3, "In Verifying", "Reopened"));
        History(againDone, (9.5, "To Do", "In Progress"), (8.5, "In Progress", "Done"));
        issues.First(x => x.Key == againNew).Created = AppClock.Now.AddDays(-2);

        // Not finished: done here, but the parent has not reached Ready To Test.
        var review = add("DNTUM", Bug, "Review Code", "[DNTU] Lỗi làm tròn điểm trung bình học kỳ", "Medium", 0, 0);
        add("DNTUM", Sub, "Done", "[DNTU] Lỗi làm tròn điểm trung bình học kỳ", "Medium", 5, -1, parent: review);
        add("DNTUM", Sub, "Rejected", "[DNTU] Tách riêng phần làm tròn điểm rèn luyện", "Low", 0, null, parent: review);
        History(review, (4, "Ready to Develop", "In Developing"), (1, "In Developing", "Review Code"));

        // Not finished either, with everything to be careful about when moving the parent on: it is
        // somebody else's, its steps pass Review Code and another person's subtask is still open.
        var careful = add("HUFI", Bug, "In Developing", "[HUFI] Sai số dư khi hoàn học phí", "High", 0, 4, mine: false);
        add("HUFI", Sub, "Done", "[HUFI] Tính lại số dư khi hoàn học phí", "High", 3, -1, parent: careful);
        add("HUFI", Sub, "In Progress", "[HUFI] Màn hình hoàn học phí", "High", 4, 2, mine: false, parent: careful);
        History(careful, (5, "Ready to Develop", "In Developing"));

        // Finished: somebody else's parent past Ready To Test, and an epic (no such status).
        var others = add("GDUM", Bug, "In Testing", "[GDU] Không in được bảng điểm tiếng Anh", "High", 0, 3, mine: false);
        add("GDUM", Sub, "Done", "[GDU] Không in được bảng điểm tiếng Anh", "High", 2.5, -2, parent: others);
        var epic = add("HUFI", "10000", "In Progress", "[HUFI] Nâng cấp cổng thanh toán", "Medium", 0, 40);
        add("HUFI", Sub, "Done", "[HUFI] Khảo sát cổng thanh toán hiện tại", "Medium", 6, -8, parent: epic);

        // Open work: late, waiting for a customer, and one without a due date or an estimate.
        add("HUFI", Sub, "In Progress", "[HUFI] Kết nối thử với ngân hàng", "High", 8, -2, parent: epic);
        add("GDUM", Sub, "Waiting for customer", "[GDU] Chờ trường gửi mẫu bảng điểm", "Medium", 1, -3, parent: others);
        add("HUFI", Sub, "To Do", "[HUFI] Viết tài liệu cấu hình cổng thanh toán", "Low", 0, null, parent: epic);

        // Picked up by somebody else only: still waiting for me.
        var shared = add("VLUM", Bug, "Open", "[VLU] Không tải được danh sách miễn giảm", "High", 0, null);
        add("VLUM", Sub, "In Progress", "[VLU] Kiểm tra dữ liệu miễn giảm", "High", 2, 1, mine: false, parent: shared);

        // Finished without an hour logged.
        add("HUFI", Sub, "Done", "[HUFI] Rà soát log giao dịch cổng thanh toán", "Low", 0, -1, parent: epic);

        // The older samples have subtasks without a parent, which a real Jira never has.
        foreach (var issue in issues.Where(x => x.Subtask && x.Parent.Length == 0))
        {
            issue.Parent = issue.Project == "GDUM" ? others : epic;
        }

        foreach (var issue in issues)
        {
            issue.ParentSummary = issues.FirstOrDefault(x => x.Key == issue.Parent)?.Summary ?? string.Empty;
            issue.SubtaskCount = issues.Count(x => x.Parent == issue.Key);
        }
    }

    private static JiraStatusMove Move(double daysAgo, string from, string to) => new(
        AppClock.Now.AddDays(-daysAgo),
        SampleStatuses.First(x => x.Name == from).Id,
        from,
        SampleStatuses.First(x => x.Name == to).Id,
        to,
        "Sample Jira User");

    private List<JiraStatusMove> HistoryOf(JiraWorkIssue issue)
    {
        if (_histories.TryGetValue(issue.Key, out var known))
        {
            return known;
        }

        return !issue.Subtask || issue.StatusCategory == "new" ? []
            : issue.Status == "In Progress" ? [Move(3, "To Do", "In Progress")]
            : [Move(3, "To Do", "In Progress"), Move(2, "In Progress", issue.Status)];
    }

    public Task<Dictionary<string, List<JiraStatusMove>>> GetStatusHistoryAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default) =>
        Task.FromResult(WorkIssues()
            .Where(x => issueKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(x => x.Key, HistoryOf));

    public Task<JiraIssueTimeline> GetTimelineAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Jira API lỗi 404: Issue Does Not Exist");
        var moves = HistoryOf(issue);
        var started = moves.FirstOrDefault(x => x.To == "In Progress");
        return Task.FromResult(new JiraIssueTimeline
        {
            Created = issue.Created,
            Moves = moves,
            Logs = (!issue.Subtask || started is null || issue.EstimateSeconds is not { } seconds
                ? new List<JiraTimelineLog>()
                :
                [
                    new JiraTimelineLog { At = started.At.AddHours(1), By = issue.Assignee, Seconds = seconds / 2, Comment = "Đọc yêu cầu, tìm nguyên nhân.\nThử lại trên dữ liệu mẫu." },
                    // Work that is not finished has half of its estimate left.
                    .. issue.StatusCategory != "done" ? new List<JiraTimelineLog>()
                        : [new JiraTimelineLog { At = started.At.AddHours(3), By = issue.Assignee, Seconds = seconds / 2, Comment = string.Empty }]
                ]).Concat(AddedLogs(issue)).OrderBy(x => x.At).ToList()
        });
    }
}
