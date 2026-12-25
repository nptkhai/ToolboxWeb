using System.Globalization;
using System.Net;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// The Schedule screen in the sample Jira (Jira__UseFakeData=true): a week with work in it, and
// writing dates. Three sample titles play what a real Jira does on a bad day:
//   [refuse]     Jira answers 400, nothing changes
//   [lost]       changed, but the answer never arrives
//   [moved]      somebody moves the due date in Jira while the page is open
public sealed partial class FakeJiraClient
{
    private void AddScheduleSamples(AddSample add)
    {
        const string Sub = "10101";

        // Days counted from Monday of this week, so the sample week looks the same on every day.
        var monday = -(((int)AppClock.Today.DayOfWeek + 6) % 7);
        int Day(int fromMonday) => monday + fromMonday;

        var enrol = add("VLUM", "10001", "In Developing", "[VLU] Đăng ký học phần theo tiến độ đào tạo", "High", 0, Day(4));
        add("VLUM", Sub, "Done", "[VLU] API kiểm tra điều kiện đăng ký", "High", 6, Day(0), parent: enrol);
        add("VLUM", Sub, "To Do", "[VLU] Màn hình chọn lớp học phần", "High", 5, Day(3), parent: enrol);
        add("VLUM", Sub, "To Do", "[VLU] Báo trùng lịch khi đăng ký", "High", 4, Day(3), parent: enrol);
        add("VLUM", Sub, "To Do", "[VLU] Kiểm thử đăng ký học phần đồng thời", "Medium", 3, Day(4), parent: enrol);
        add("VLUM", Sub, "To Do", "[VLU] Gửi email xác nhận đăng ký", "Medium", 2, Day(8), parent: enrol);

        var fees = add("DNTUM", "10102", "In Developing", "[DNTU] Đối soát học phí với ngân hàng", "Medium", 0, null);
        add("DNTUM", Sub, "To Do", "[DNTU] Đọc tệp sao kê của ngân hàng", "Medium", 3, Day(4), parent: fees);
        add("DNTUM", Sub, "To Do", "[DNTU] Báo cáo chênh lệch đối soát", "Low", 4, Day(9), parent: fees);
        add("DNTUM", Sub, "To Do", "[DNTU] Viết hướng dẫn đối soát cho kế toán", "Low", 0, null, parent: fees);
        add("DNTUM", Sub, "To Do", "[DNTU] [refuse] Hạn bị Jira từ chối", "Low", 1, null, parent: fees);
        add("DNTUM", Sub, "To Do", "[DNTU] [lost] Lưu được nhưng mất câu trả lời", "Low", 1, null, parent: fees);
        add("DNTUM", Sub, "To Do", "[DNTU] [moved] Hạn vừa bị người khác đổi", "Low", 1, null, parent: fees);
    }

    public async Task UpdatePlanAsync(string issueKey, JiraPlanUpdate update, CancellationToken cancellationToken = default)
    {
        await Task.Delay(200, cancellationToken);
        lock (_workLock)
        {
            var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new JiraApiException(HttpStatusCode.NotFound, "{\"errorMessages\":[\"Issue Does Not Exist\"],\"errors\":{}}");
            bool Plays(string word) => issue.Summary.Contains(word, StringComparison.OrdinalIgnoreCase);
            if (Plays("[refuse]"))
            {
                throw new JiraApiException(HttpStatusCode.BadRequest, "{\"errorMessages\":[],\"errors\":{\"duedate\":\"The sample Jira refuses this date.\"}}");
            }

            if (update.SetDueDate)
            {
                issue.DueDate = update.DueDate;
            }

            if (update.EstimateMinutes is { } minutes)
            {
                issue.EstimateSeconds = minutes * 60L;
            }

            issue.Updated = AppClock.Now;
            if (Plays("[lost]") && _playedOnce.Add("plan:" + issue.Key))
            {
                throw new TaskCanceledException("The sample Jira did not answer.");
            }
        }
    }

    // [moved]: the first look after the list was read already finds another due date.
    private void PlayMoved(JiraWorkIssue issue)
    {
        if (issue.Summary.Contains("[moved]", StringComparison.OrdinalIgnoreCase) && _playedOnce.Add("moved:" + issue.Key))
        {
            issue.DueDate = AppClock.Today.AddDays(12).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    // As the history shows them: half of an open subtask's estimate is logged once it is started, all of a finished one's.
    private long SpentOf(JiraWorkIssue issue) =>
        AddedLogs(issue).Sum(x => x.Seconds)
        + (!issue.Subtask || issue.StatusCategory == "new" ? 0 : (issue.EstimateSeconds ?? 0) / (issue.StatusCategory == "done" ? 1 : 2));
}
