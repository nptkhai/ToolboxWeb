using System.Globalization;
using System.Net;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// The Project tree screen in the sample Jira (Jira__UseFakeData=true): NTTM is a project with every
// kind of branch, EMSPRO2 one as big as the biggest real one (over 12,000 issues), MAINTDEPT one
// whose create screens have no Epic Link. Its issues belong to other people, so the other screens
// keep their own samples. Creating an issue plays the same words in a title as creating a subtask
// (FakeJiraClient.Subtasks.cs): [refuse], [lost], [late], [gone].
public sealed partial class FakeJiraClient
{
    private const string EpicType = "10000";

    // Issue key → its Epic Link, for the issues made for this screen and those made from it.
    private readonly Dictionary<string, string> _epicOf = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<JiraTreeLink> _parentLinks = [];

    private void AddTreeSamples(List<JiraWorkIssue> issues, AddSample add)
    {
        const string Story = "10001";
        const string Task = "10100";
        const string Sub = "10101";
        const string Bug = "10102";
        const string Release = "10201";
        const string Support = "10203";
        var from = issues.Count;

        string Under(string epic, string key)
        {
            _epicOf[key] = epic;
            return key;
        }

        string Add(string type, string status, string summary, string priority = "Medium", double hours = 0, int? due = null, string parent = "", string project = "NTTM") =>
            add(project, type, status, summary, priority, hours, due, mine: false, parent: parent);

        var contract = Add(EpicType, "To Do", "HĐ: 04/2024/HĐ-ASC-NTT (Ngày hết hạn: 31/12/2024)", hours: 24);
        var running = Add(EpicType, "In Progress", "ISSUES", hours: 10);
        var center = Add(EpicType, "To Do", "CALLCENTER");
        var release = Add(Release, "To Do", "RELEASE", hours: 6);
        var meeting = Under(contract, Add(Task, "Done", "MEETING", hours: 4));
        _parentLinks.AddRange([new(contract, running), new(contract, center), new(contract, release)]);
        // Linked twice: the Epic Link decides, the other link still shows in the list of links.
        _parentLinks.Add(new(center, meeting));

        var story = Under(running, Add(Story, "In Developing", "Bổ sung API đồng bộ trạng thái hồ sơ sinh viên", "High", 8, 3));
        Add(Sub, "Done", "Viết endpoint webhook nhận callback từ cổng dịch vụ công", "High", 4, -2, story);
        Add(Sub, "In Progress", "Xử lý hàng đợi gửi lại khi API đích quá thời gian chờ", "Medium", 4, 1, story);
        Add(Sub, "To Do", "Kiểm thử đồng bộ với dữ liệu 5.000 hồ sơ và ghi lại các trường hợp lệch trạng thái giữa hai hệ thống", "Medium", 0, null, story);
        Under(running, Add(Bug, "Open", "Lỗi không hiển thị tệp đính kèm trên màn hình duyệt", "Highest", 4, -1));
        Under(running, Add(Support, "Waiting for customer", "Hỗ trợ khôi phục dữ liệu điểm rèn luyện", "Low", 1));
        // Subtasks right under an epic, as a quarter of the real ones are.
        Add(Sub, "Done", "Họp giao ban tuần 50", "Low", 1, -7, running);
        Add(Sub, "To Do", "Họp giao ban tuần 51", "Low", 1, 0, running);

        var finished = Add(EpicType, "Done", "HĐ: 21/2023/HĐ-ASC-NTT");
        Under(finished, Add(Task, "Done", "Đối soát giao dịch VietQR cuối ngày", hours: 6));
        // More children than one page of the branch table.
        var many = Add(EpicType, "In Progress", "HĐ số 01/2026/HĐ-NTT-ASC");
        for (var i = 1; i <= 64; i++)
        {
            Under(many, Add(i % 3 == 0 ? Bug : Task, i % 4 == 0 ? "Done" : "To Do", $"Hạng mục {i:00} của hợp đồng 2026", hours: i % 5));
        }

        Add(Task, "In Progress", "[NTT] Kiểm tra lịch giảng dạy tuần trên Safari", hours: 4);
        // Its epic is in another project.
        Under(issues.First(x => x.Project == "HUFI" && x.IssueTypeId == EpicType).Key, Add(Story, "In Analysis", "Dùng chung cổng thanh toán với HUFI", hours: 12));
        // Links that go round in a circle: nothing may get lost.
        var ringA = Add(EpicType, "To Do", "Vòng lặp A");
        var ringB = Add(EpicType, "To Do", "Vòng lặp B");
        _parentLinks.AddRange([new(ringA, ringB), new(ringB, ringA)]);

        var department = Add(EpicType, "In Progress", "Hoạt động phòng MAINT", project: "MAINTDEPT");
        Add(Sub, "To Do", "[MAINT] Họp trao đổi công việc tuần", "Medium", 1, 1, department, "MAINTDEPT");

        var epic = string.Empty;
        var parent = string.Empty;
        for (var i = 0; i < 12400; i++)
        {
            if (i % 400 == 0)
            {
                epic = Add(EpicType, "In Progress", $"Phân hệ {i / 400 + 1:00}", project: "EMSPRO2");
            }

            if (i % 5 == 0)
            {
                parent = Under(epic, Add(Story, i % 3 == 0 ? "Done" : "In Developing", $"Chức năng {i / 5 + 1:0000}", project: "EMSPRO2"));
            }
            else
            {
                Add(Sub, i % 2 == 0 ? "Done" : "To Do", $"Phần việc {i + 1:00000}", hours: 1, parent: parent, project: "EMSPRO2");
            }
        }

        var made = issues.Skip(from).ToList();
        var titles = made.ToDictionary(x => x.Key, x => x.Summary);
        var counts = made.Where(x => x.Subtask).GroupBy(x => x.Parent).ToDictionary(x => x.Key, x => x.Count());
        foreach (var issue in made)
        {
            issue.ParentSummary = titles.GetValueOrDefault(issue.Parent, string.Empty);
            issue.SubtaskCount = counts.GetValueOrDefault(issue.Key);
            issue.Created = AppClock.Now.AddDays(-20);
        }
    }

    // In the order they were made, which stands for Jira's rank here.
    private List<JiraWorkIssue> InProject(string project) =>
        WorkIssues().Where(x => string.Equals(x.Project, project, StringComparison.OrdinalIgnoreCase)).ToList();

    public async Task<JiraTreePage> GetTreePageAsync(string project, bool subtasks, int startAt, int maxResults, CancellationToken cancellationToken = default)
    {
        await Task.Delay(subtasks ? 400 : 150, cancellationToken);
        lock (_workLock)
        {
            var all = InProject(project).Where(x => x.Subtask == subtasks).ToList();
            return new JiraTreePage(
                all.Skip(startAt).Take(maxResults).Select(x => new JiraTreeIssue
                {
                    Key = x.Key,
                    Summary = x.Summary,
                    TypeId = x.IssueTypeId,
                    Type = x.IssueType,
                    Subtask = x.Subtask,
                    StatusId = x.StatusId,
                    Status = x.Status,
                    Category = x.StatusCategory,
                    Parent = x.Parent,
                    Epic = _epicOf.GetValueOrDefault(x.Key, string.Empty)
                }).ToList(),
                all.Count);
        }
    }

    public Task<List<JiraTreeLink>> GetParentLinksAsync(string project, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            WorkIssues();
            return Task.FromResult(_parentLinks.Where(x => x.Parent.StartsWith(project + "-", StringComparison.OrdinalIgnoreCase)).ToList());
        }
    }

    public async Task<JiraBranch> GetBranchAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        await Task.Delay(150, cancellationToken);
        JiraWorkIssue issue;
        try
        {
            issue = Issue(issueKey);
        }
        catch (InvalidOperationException)
        {
            throw new JiraApiException(HttpStatusCode.NotFound, "{\"errorMessages\":[\"Issue Does Not Exist\"],\"errors\":{}}");
        }

        var links = _parentLinks.Where(x => x.Parent == issue.Key).Select(x => Link("is parent of", x.Child))
            .Concat(_parentLinks.Where(x => x.Child == issue.Key).Select(x => Link("is child of", x.Parent)))
            .ToList();
        if (issue.Summary.StartsWith("Bổ sung API", StringComparison.Ordinal))
        {
            links.Add(Link("relates to", WorkIssues().First(x => x.Project == "HUFI").Key));
        }

        return new JiraBranch
        {
            Row = TreeRow(issue),
            Creator = issue.CreatorName == Username ? "Sample Jira User" : "Khai T. T.",
            DescriptionHtml = issue.Summary == "CALLCENTER" ? string.Empty : (await GetIssueDetailAsync(issue.Key, cancellationToken)).DescriptionHtml,
            Epic = _epicOf.GetValueOrDefault(issue.Key, string.Empty),
            Links = links
        };

        JiraIssueLink Link(string relation, string key)
        {
            var other = Issue(key);
            return new JiraIssueLink(relation, other.Key, other.Summary, other.IssueType, other.Status, other.StatusCategory);
        }

        JiraWorkIssue Issue(string key) => WorkIssues().First(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<List<JiraTreeRow>> GetTreeRowsAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        await Task.Delay(150, cancellationToken);
        var keys = issueKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return WorkIssues().Where(x => keys.Contains(x.Key)).Select(TreeRow).ToList();
    }

    // Jira's aggregate fields: the issue and its subtasks.
    private JiraTreeRow TreeRow(JiraWorkIssue issue)
    {
        var all = WorkIssues().Where(x => x.Subtask && x.Parent == issue.Key).Append(issue).ToList();
        return new JiraTreeRow
        {
            Issue = Copy(issue),
            EstimateSeconds = all.Sum(x => x.EstimateSeconds ?? 0),
            SpentSeconds = all.Sum(SpentOf),
            LeftSeconds = all.Sum(x => Math.Max(0, (x.EstimateSeconds ?? 0) - SpentOf(x)))
        };
    }

    public async Task<JiraIssueForm> GetIssueFormAsync(string project, CancellationToken cancellationToken = default)
    {
        var types = await GetIssueTypesAsync(cancellationToken);
        var priorities = await GetPrioritiesAsync(cancellationToken);
        var takesEpic = project != "MAINTDEPT";
        List<string> fields = ["summary", "issuetype", "project", "priority", "duedate", "timetracking", "description", "assignee"];
        return new JiraIssueForm
        {
            Project = project,
            Subtask = true,
            Types = types.Where(x => !x.Subtask && x.Id != EpicType).Select(x => new JiraIssueTypeForm
            {
                Id = x.Id,
                Name = x.Name.Trim(),
                Fields = takesEpic ? [.. fields, "customfield_10107"] : fields,
                TakesEpic = takesEpic,
                Priorities = priorities,
                DefaultPriorityId = "3",
                // One sample type asks for a field Toolkit cannot fill, to show the "do it in Jira" case.
                OtherRequired = x.Id == "10201" ? ["Fix Version/s"] : []
            }).ToList()
        };
    }

    public Task<int> GetLastNumberAsync(string project, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            return Task.FromResult(InProject(project).Select(x => SampleNumber(x.Key)).DefaultIfEmpty(0).Max());
        }
    }

    private static int SampleNumber(string key) => int.Parse(key[(key.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture);

    public async Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default)
    {
        bool Plays(string word) => issue.Summary.Contains(word, StringComparison.OrdinalIgnoreCase);

        await Task.Delay(300, cancellationToken);
        if (Plays("[refuse]"))
        {
            throw new JiraApiException(HttpStatusCode.BadRequest, "{\"errorMessages\":[],\"errors\":{\"summary\":\"The sample Jira refuses this title.\"}}");
        }

        if (Plays("[late]"))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None);
                AddIssue(issue);
            }, CancellationToken.None);
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        if (Plays("[gone]") && PlaysFirst(issue.Summary))
        {
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        var key = AddIssue(issue);
        return Plays("[lost]") ? throw new TaskCanceledException("The sample Jira did not answer.") : key;
    }

    private string AddIssue(JiraNewIssue issue)
    {
        lock (_workLock)
        {
            var status = SampleStatuses.First(x => x.Name == "To Do");
            var number = InProject(issue.Project).Select(x => SampleNumber(x.Key)).DefaultIfEmpty(0).Max() + 1;
            var key = issue.Project + "-" + number.ToString(CultureInfo.InvariantCulture);
            WorkIssues().Add(new JiraWorkIssue
            {
                Key = key,
                Summary = issue.Summary,
                Project = issue.Project,
                StatusId = status.Id,
                Status = status.Name,
                StatusCategory = status.Category,
                IssueTypeId = issue.IssueTypeId,
                IssueType = GetIssueTypesAsync().Result.First(x => x.Id == issue.IssueTypeId).Name.Trim(),
                Priority = GetPrioritiesAsync().Result.FirstOrDefault(x => x.Id == issue.PriorityId)?.Name ?? "Medium",
                Assignee = GetUsersAsync().Result.FirstOrDefault(x => x.Name == issue.AssigneeName)?.DisplayName ?? string.Empty,
                AssigneeName = issue.AssigneeName,
                CreatorName = Username,
                Reporter = "Sample Jira User",
                DueDate = issue.DueDate.Length > 0 ? issue.DueDate : null,
                EstimateSeconds = SampleSeconds(issue.Estimate),
                Updated = AppClock.Now,
                Created = AppClock.Now,
                SubtaskCount = 0
            });
            if (issue.EpicKey.Length > 0)
            {
                _epicOf[key] = issue.EpicKey;
            }

            return key;
        }
    }
}
