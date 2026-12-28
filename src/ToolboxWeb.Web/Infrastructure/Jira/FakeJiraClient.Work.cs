using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Sample data for the Workflow screen (Jira__UseFakeData=true): issues that follow the sample
// workflows of FakeJiraClient, and a small JQL reader for the queries that screen builds
// (project / issuetype / assignee / status / statusCategory with in, not in, =, !=, AND, OR, NOT),
// and for the Requests screen (parent, updated >= -Nd, subTaskIssueTypes(), standardIssueTypes()).
public sealed partial class FakeJiraClient
{
    private List<JiraWorkIssue>? _workIssues;
    private readonly object _workLock = new();

    private List<JiraWorkIssue> WorkIssues()
    {
        lock (_workLock)
        {
            return _workIssues ??= BuildWorkIssues();
        }
    }

    public Task<JiraWorkSearchResult> SearchWorkAsync(string jql, int maxIssues, IReadOnlyList<string>? extraFields = null, bool strict = false, CancellationToken cancellationToken = default)
    {
        var matches = Matching(jql);
        var page = matches.Take(maxIssues).Select(Copy).ToList();
        return Task.FromResult(new JiraWorkSearchResult { Issues = page, Total = matches.Count, Truncated = matches.Count > page.Count });
    }

    public Task<int> CountIssuesAsync(string jql, CancellationToken cancellationToken = default) =>
        Task.FromResult(Matching(jql).Count);

    public Task<JiraIssueDetail> GetIssueDetailAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Jira API lỗi 404: Issue Does Not Exist");
        var number = int.Parse(issue.Key[(issue.Key.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture);
        var description = new StringBuilder()
            .Append("<p>").Append(System.Net.WebUtility.HtmlEncode(issue.Summary)).Append(".</p>")
            .Append("<p><b>Bước tái hiện</b></p><ol><li>Mở màn hình liên quan.</li><li>Thực hiện thao tác như mô tả.</li></ol>")
            .Append("<p>Kết quả mong đợi: hệ thống xử lý đúng. Xem thêm <a href=\"/browse/").Append(issue.Key).Append("\">").Append(issue.Key).Append("</a>.</p>");
        if (number % 7 == 0)
        {
            // Rendered HTML is never trusted: the page cleans it (DOMPurify), so none of this runs.
            description.Append("<script>window.__fakeJiraScript = true;</script><img src=\"data:image/gif;base64,R0lGODlhAQABAAAAACw=\" onerror=\"window.__fakeJiraImg = true\" alt=\"\">");
        }

        description.Append(FileLinksHtml(issue));
        var comments = CommentsOf(issue);
        return Task.FromResult(new JiraIssueDetail
        {
            Key = issue.Key,
            Issue = Copy(issue),
            Attachments = FilesOf(issue).Select(x => x.Info).ToList(),
            DescriptionHtml = description.ToString(),
            Created = AppClock.Now.AddDays(-number % 20),
            Comments = comments,
            CommentTotal = comments.Count
        });
    }

    // Which sample workflow an issue follows: the same rules as the sample schemes (PSRL has its
    // own; a project with no known scheme gets the task workflow, as a real Jira would give it one).
    private static string FakeWorkflowOf(JiraWorkIssue issue)
    {
        if (issue.Project == "PSRL")
        {
            return "Build Release Workflow ver1.0";
        }

        return issue.IssueTypeId switch
        {
            "10001" => "Us Ongoing Workflow v1.0",
            "10100" or "10101" => "Task & Sub Task Workflow ver1.0",
            "10203" => "Support Workflow ver1.0",
            "10201" => "Build Release Workflow ver1.0",
            "10000" or "10200" => "Epic Wbs Workflow ver1.0",
            _ => issue.Project == "ASC" ? "Task & Sub Task Workflow ver1.0" : "Bug Workflow ver1.0"
        };
    }

    public Task<List<JiraTransitionOption>> GetTransitionsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Jira API lỗi 404: Issue Does Not Exist");
        return Task.FromResult(FakeTransitions(issue));
    }

    private static List<JiraTransitionOption> FakeTransitions(JiraWorkIssue issue)
    {
        var workflow = FakeWorkflowOf(issue);
        var index = Array.FindIndex(SampleWorkflows, x => x.Name == workflow);
        var options = new List<JiraTransitionOption>();
        for (var i = 0; i < SampleWorkflows[index].Steps.Length; i++)
        {
            var step = SampleWorkflows[index].Steps[i];
            var arrow = step.IndexOf('>');
            var colon = step.IndexOf(':');
            if (step[..arrow] != issue.Status)
            {
                continue;
            }

            var to = SampleStatuses.First(x => x.Name == step[(arrow + 1)..colon]);
            var done = to.Category == "done";
            // One sample step asks for a field Toolkit cannot fill, to show the "do it in Jira" case.
            var other = workflow == "Us Ongoing Workflow v1.0" && to.Name == "Done" ? new List<string> { "Fix Version/s" } : [];
            options.Add(new JiraTransitionOption(
                (index * 100 + i + 11).ToString(CultureInfo.InvariantCulture), step[(colon + 1)..], to.Id, to.Name, to.Category, done, done, other,
                // As the company's Jira does: the screen of this step insists on the title.
                NeedsSummary: to.Name == "In Developing"));
        }

        return options;
    }

    public Task TransitionAsync(string issueKey, string transitionId, string? resolutionId, bool withSummary = false, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Jira API lỗi 404: Issue Does Not Exist");
            var option = FakeTransitions(issue).FirstOrDefault(x => x.Id == transitionId)
                ?? throw new InvalidOperationException("Jira API lỗi 400: {\"errorMessages\":[\"It seems that you have tried to perform a workflow operation that is not valid for the current state of this issue.\"],\"errors\":{}}");
            if (issue.Summary.Contains("[stuck]", StringComparison.OrdinalIgnoreCase) && _playedOnce.Add(issue.Summary))
            {
                throw new InvalidOperationException("Jira API lỗi 400: {\"errorMessages\":[\"The sample Jira refuses the first move.\"],\"errors\":{}}");
            }

            if (option.OtherRequired.Count > 0)
            {
                throw new InvalidOperationException("Jira API lỗi 400: {\"errorMessages\":[],\"errors\":{\"fixVersions\":\"Fix Version/s is required.\"}}");
            }

            if (option.NeedsSummary && !withSummary)
            {
                throw new InvalidOperationException("Jira API lỗi 400: {\"errorMessages\":[],\"errors\":{\"summary\":\"You must specify a summary of the issue.\"}}");
            }

            if (option.NeedsResolution && string.IsNullOrEmpty(resolutionId))
            {
                throw new InvalidOperationException("Jira API lỗi 400: {\"errorMessages\":[],\"errors\":{\"resolution\":\"Resolution is required.\"}}");
            }

            issue.StatusId = option.ToStatusId;
            issue.Status = option.ToStatus;
            issue.StatusCategory = option.ToCategory;
            issue.Updated = AppClock.Now;
        }

        return Task.CompletedTask;
    }

    private List<JiraWorkIssue> Matching(string jql)
    {
        var condition = JqlCondition(jql);
        var expression = condition.Length == 0 ? null : new FakeJql(condition, Username).Parse();
        var found = WorkIssues().Where(issue => expression is null || expression(issue));
        // The two orders the app and the Jira assistant ask for.
        return (OrderByDue().IsMatch(jql)
            ? found.OrderBy(x => x.DueDate is null).ThenBy(x => x.DueDate, StringComparer.Ordinal).ThenByDescending(x => x.Updated)
            : found.OrderByDescending(x => x.Updated)).ToList();
    }

    [GeneratedRegex(@"order\s+by\s+due(date)?\b(?!\s+desc)", RegexOptions.IgnoreCase)]
    private static partial Regex OrderByDue();

    private static string JqlCondition(string jql)
    {
        var at = jql.IndexOf("order by", StringComparison.OrdinalIgnoreCase);
        return (at >= 0 ? jql[..at] : jql).Trim();
    }

    private JiraWorkIssue Copy(JiraWorkIssue x) => new()
    {
        Key = x.Key, Summary = x.Summary, Project = x.Project, StatusId = x.StatusId, Status = x.Status, StatusCategory = x.StatusCategory,
        IssueTypeId = x.IssueTypeId, IssueType = x.IssueType, Subtask = x.Subtask, Priority = x.Priority, Assignee = x.Assignee,
        AssigneeName = x.AssigneeName, CreatorName = x.CreatorName, Reporter = x.Reporter, DueDate = x.DueDate, EstimateSeconds = x.EstimateSeconds, Updated = x.Updated,
        Parent = x.Parent, ParentSummary = x.ParentSummary, Created = x.Created, SubtaskCount = x.SubtaskCount, SpentSeconds = SpentOf(x), SubTaskType = SubTaskTypeOf(x)
    };

    // The sample titles name their kind ("Meeting: …"); a subtask without one is development work.
    private static string SubTaskTypeOf(JiraWorkIssue x) =>
        x.Subtask ? SampleSubTaskTypes.FirstOrDefault(type => x.Summary.Contains(type, StringComparison.OrdinalIgnoreCase)) ?? SampleSubTaskTypes[0] : string.Empty;

    private List<JiraWorkIssue> BuildWorkIssues()
    {
        var types = GetIssueTypesAsync().Result.ToDictionary(x => x.Id);
        var today = AppClock.Today;
        var me = Username;
        var issues = new List<JiraWorkIssue>();
        var sequence = 100;

        string Add(string project, string typeId, string status, string summary, string priority, double hours, int? due, bool mine = true, string parent = "")
        {
            var sample = SampleStatuses.First(x => x.Name == status);
            sequence += 3;
            issues.Add(new JiraWorkIssue
            {
                Key = project + "-" + sequence.ToString(CultureInfo.InvariantCulture),
                Summary = summary,
                Project = project,
                StatusId = sample.Id,
                Status = sample.Name,
                StatusCategory = sample.Category,
                IssueTypeId = typeId,
                IssueType = types[typeId].Name.Trim(),
                Subtask = types[typeId].Subtask,
                Priority = priority,
                Assignee = mine ? "Sample Jira User" : "Tranh N. H.",
                AssigneeName = mine ? me : "tranhnh",
                Reporter = mine ? "Khai T. T." : "Sample Jira User",
                DueDate = due is null ? null : today.AddDays(due.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                EstimateSeconds = hours <= 0 ? null : (long)(hours * 3600),
                Updated = AppClock.Now.AddMinutes(-sequence * 13),
                Created = AppClock.Now.AddDays(-10).AddMinutes(sequence),
                Parent = parent
            });
            return issues[^1].Key;
        }

        // Bug Workflow ver1.0 (Bug, Bug after release; Enhancement, Improvement, New Feature by default)
        Add("VLUM", "10102", "Open", "[VLU] Lỗi không lưu được điểm thành phần", "High", 4, 1);
        Add("VLUM", "10102", "In Developing", "[VLU] Sai tổng tín chỉ trên phiếu đăng ký", "Highest", 6, -2);
        Add("HUFI", "10202", "Review Code", "[HUFI] Lỗi xuất Excel danh sách lớp sau khi phát hành", "High", 3, 0);
        Add("DNTUM", "10102", "In Testing", "[DNTU] Không gửi được email thông báo học phí", "Medium", 2, 2);
        Add("GDUM", "10400", "Ready to Develop", "[GDU] Bổ sung lọc theo khoa ở màn hình E033", "Medium", 5, 5);
        Add("VLUM", "10500", "In Analysis", "[VLU] Cải thiện tốc độ tải bảng điểm", "Low", 8, 10);
        Add("HUFI", "10102", "Reopened", "[HUFI] Lỗi phân quyền giảng viên chủ nhiệm", "High", 2, -1);
        Add("DNTUM", "10102", "Closed", "[DNTU] Sửa chính tả trên biên lai", "Low", 1, -5);
        Add("VLUM", "10102", "Open", "[VLU] Trùng lịch thi khi đổi phòng", "Medium", 3, 3, mine: false);

        // Us Ongoing Workflow v1.0 (Story)
        Add("VLUM", "10001", "In Analysis", "[VLU] Quản lý môn học xếp TKB theo học kỳ phụ", "Medium", 16, 7);
        Add("HUFI", "10001", "Review US", "[HUFI] Đăng ký học phần ngoài chương trình", "High", 24, 4);
        Add("GDUM", "10001", "IN BE", "[GDU] API đồng bộ điểm với cổng thông tin", "Medium", 12, 2);
        Add("DNTUM", "10001", "Pending", "[DNTU] Thanh toán học phí qua ví điện tử", "Low", 20, 14);

        // Task & Sub Task Workflow ver1.0 (Task, Sub-task)
        Add("VLUM", "10100", "To Do", "[VLU] Chuẩn bị dữ liệu kiểm thử học kỳ mới", "Medium", 4, 1);
        Add("VLUM", "10101", "In Progress", "[VLU] Developing: màn hình danh sách lớp", "Medium", 6, 0, parent: "VLUM-170");
        Add("HUFI", "10101", "In Progress", "[HUFI] Meeting: chốt yêu cầu với khách hàng", "Low", 1, -1);
        Add("GDUM", "10101", "Pending", "[GDU] Release / Deploy bản 2.3", "Medium", 2, 2);
        Add("DNTUM", "10100", "Done", "[DNTU] Cập nhật tài liệu hướng dẫn", "Low", 2, -3);

        // Support Workflow ver1.0 (Support)
        Add("VLUM", "10203", "Waiting for support", "[VLU] Hỗ trợ khôi phục tài khoản sinh viên", "High", 1, 0);
        Add("HUFI", "10203", "In Following Up", "[HUFI] Hỗ trợ kiểm tra lịch học bị trống", "Medium", 2, 1);
        Add("GDUM", "10203", "Waiting for customer", "[GDU] Xác nhận dữ liệu điểm rèn luyện", "Low", 1, 3);

        // Build Release Workflow ver1.0 (Build Release; every type of PSRL)
        Add("VLUM", "10201", "Waiting for approval", "[VLU] Build release 2026.12", "High", 3, 1);
        Add("PSRL", "10100", "In Progress", "Đóng gói bản cập nhật tháng 12", "Medium", 4, 2);
        Add("PSRL", "10102", "To Do", "Kiểm tra bản build trước khi phát hành", "Medium", 2, 4);

        // Epic Wbs Workflow ver1.0 (Epic, WBS)
        Add("HUFI", "10000", "In Progress", "[HUFI] WBS module quản lý đào tạo", "Medium", 40, 30);
        Add("VLUM", "10200", "To Do", "[VLU] WBS cổng thông tin sinh viên giai đoạn 2", "Low", 32, 45);

        // A project no workflow scheme is known for ("Other" tab)
        Add("ASC", "10100", "In Progress", "Rà soát quy trình hỗ trợ nội bộ", "Medium", 3, 2);
        Add("ASC", "10100", "To Do", "Chuẩn bị báo cáo tháng", "Low", 2, 6);
        AddScheduleSamples(Add);
        AddRequestSamples(issues, Add);
        AddTreeSamples(issues, Add);
        return issues;
    }

    /// <summary>Just enough JQL for the Workflow screen's queries; unknown clauses match everything.</summary>
    private sealed class FakeJql
    {
        private readonly List<string> _tokens;
        private readonly string _me;
        private int _at;

        public FakeJql(string text, string me)
        {
            _tokens = Tokenize(text);
            _me = me;
        }

        public Func<JiraWorkIssue, bool> Parse()
        {
            var result = Or();
            return result;
        }

        private string? Peek => _at < _tokens.Count ? _tokens[_at] : null;

        private bool Take(string word)
        {
            if (Peek is { } token && string.Equals(token, word, StringComparison.OrdinalIgnoreCase))
            {
                _at++;
                return true;
            }

            return false;
        }

        private Func<JiraWorkIssue, bool> Or()
        {
            var left = And();
            while (Take("or"))
            {
                var l = left;
                var right = And();
                left = x => l(x) || right(x);
            }

            return left;
        }

        private Func<JiraWorkIssue, bool> And()
        {
            var left = Not();
            while (Take("and"))
            {
                var l = left;
                var right = Not();
                left = x => l(x) && right(x);
            }

            return left;
        }

        private Func<JiraWorkIssue, bool> Not()
        {
            if (Take("not"))
            {
                var inner = Not();
                return x => !inner(x);
            }

            if (Take("("))
            {
                var inner = Or();
                Take(")");
                return inner;
            }

            return Clause();
        }

        private Func<JiraWorkIssue, bool> Clause()
        {
            var field = (Peek ?? string.Empty).ToLowerInvariant();
            _at++;
            var negate = false;
            var compare = "=";
            bool list;
            if (Take("not"))
            {
                negate = true;
                Take("in");
                list = true;
            }
            else if (Take("in"))
            {
                list = true;
            }
            else
            {
                var op = Peek ?? "=";
                _at++;
                compare = op;
                negate = op is "!=" or "!~";
                list = false;
            }

            var values = new List<string>();
            if (list && Take("("))
            {
                while (Peek is { } token && token != ")")
                {
                    if (token != ",")
                    {
                        values.Add(token);
                    }

                    _at++;
                }

                Take(")");
            }
            else if (Peek is { } single)
            {
                values.Add(single);
                _at++;
            }

            // "is EMPTY" and "is not EMPTY".
            if (compare.Equals("is", StringComparison.OrdinalIgnoreCase) && field is "due" or "duedate" or "assignee")
            {
                var filled = values is ["not", ..];
                if (filled)
                {
                    _at++;
                }

                return x => (field == "assignee" ? x.AssigneeName.Length > 0 : x.DueDate is not null) == filled;
            }

            if (field is "due" or "duedate" && values is [var given] && DayOf(given) is { } day)
            {
                // As in Jira: an issue without a due date matches no comparison.
                return x => x.DueDate is { } due && string.CompareOrdinal(due, day) is var order && compare switch
                {
                    "<" => order < 0,
                    "<=" => order <= 0,
                    ">" => order > 0,
                    ">=" => order >= 0,
                    "!=" => order != 0,
                    _ => order == 0
                };
            }

            var me = _me;
            Func<JiraWorkIssue, string, bool> test = field switch
            {
                "project" => (x, v) => string.Equals(x.Project, v, StringComparison.OrdinalIgnoreCase),
                "issuetype" or "type" => (x, v) => v.Equals("subTaskIssueTypes()", StringComparison.OrdinalIgnoreCase) ? x.Subtask
                    : v.Equals("standardIssueTypes()", StringComparison.OrdinalIgnoreCase) ? !x.Subtask
                    : x.IssueTypeId == v || string.Equals(x.IssueType, v, StringComparison.OrdinalIgnoreCase),
                "assignee" => (x, v) => string.Equals(v, "currentUser()", StringComparison.OrdinalIgnoreCase)
                    ? string.Equals(x.AssigneeName, me, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(x.AssigneeName, v, StringComparison.OrdinalIgnoreCase),
                "parent" => (x, v) => string.Equals(x.Parent, v, StringComparison.OrdinalIgnoreCase),
                // Only the relative form the Requests screen sends: updated >= -30d.
                // Who made it, for the issues made from the Project tree.
                "creator" => (x, v) => string.Equals(x.CreatorName, v.Equals("currentUser()", StringComparison.OrdinalIgnoreCase) ? me : v, StringComparison.OrdinalIgnoreCase),
                "updated" => (x, v) => x.Updated >= AppClock.Now.AddDays(int.Parse(v.TrimEnd('d'), CultureInfo.InvariantCulture)),
                "status" => (x, v) => x.StatusId == v || string.Equals(x.Status, v, StringComparison.OrdinalIgnoreCase),
                "statuscategory" => (x, v) => CategoryMatches(x.StatusCategory, v),
                "key" or "issuekey" => (x, v) => string.Equals(x.Key, v, StringComparison.OrdinalIgnoreCase),
                // Every word, in any order; the last one may go on ("đăng k*").
                "text" or "summary" => (x, v) => v.Split([' ', '"', '\\', '*'], StringSplitOptions.RemoveEmptyEntries).All(word => x.Summary.Contains(word, StringComparison.OrdinalIgnoreCase)),
                "reporter" => (x, v) => string.Equals(x.Reporter, v.Equals("currentUser()", StringComparison.OrdinalIgnoreCase) ? "Sample Jira User" : v, StringComparison.OrdinalIgnoreCase),
                "sub-task type" => (x, v) => string.Equals(SubTaskTypeOf(x), v, StringComparison.OrdinalIgnoreCase),
                _ => (_, _) => true
            };
            if (field is not ("project" or "issuetype" or "type" or "assignee" or "status" or "statuscategory" or "key" or "issuekey" or "text" or "summary" or "parent" or "updated" or "creator" or "reporter" or "sub-task type"))
            {
                return _ => true;
            }

            return x => values.Any(v => test(x, v)) != negate;
        }

        /// <summary>"2026-12-24", "-7d", "now()", "startOfDay()" and "endOfDay()" as yyyy-MM-dd; null for the rest, which match everything.</summary>
        private static string? DayOf(string value)
        {
            var today = AppClock.Today;
            DateTime? day = value.ToLowerInvariant() switch
            {
                "now()" or "startofday()" or "endofday()" => today,
                _ when DateTime.TryParseExact(value.Replace('/', '-'), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
                _ when value.EndsWith('d') && int.TryParse(value[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days) => today.AddDays(days),
                _ => null
            };
            return day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static bool CategoryMatches(string category, string value) => value.ToLowerInvariant() switch
        {
            "done" or "complete" => category == "done",
            "to do" or "new" => category == "new",
            "in progress" or "indeterminate" => category == "indeterminate",
            _ => false
        };

        private static List<string> Tokenize(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                }
                else if (ch is '"' or '\'')
                {
                    var end = text.IndexOf(ch, i + 1);
                    end = end < 0 ? text.Length : end;
                    tokens.Add(text[(i + 1)..end]);
                    i = end + 1;
                }
                else if (ch is '(' or ')' or ',')
                {
                    tokens.Add(ch.ToString());
                    i++;
                }
                else if (ch is '!' or '=' or '~' or '<' or '>')
                {
                    var op = i + 1 < text.Length && text[i + 1] is '=' or '~' ? text.Substring(i, 2) : ch.ToString();
                    tokens.Add(op);
                    i += op.Length;
                }
                else
                {
                    var start = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('(' or ')' or ',' or '=' or '!' or '~' or '"' or '<' or '>'))
                    {
                        i++;
                    }

                    var word = text[start..i];
                    // A function call such as currentUser() stays one token.
                    if (i + 1 < text.Length && text[i] == '(' && text[i + 1] == ')')
                    {
                        word += "()";
                        i += 2;
                    }

                    tokens.Add(word);
                }
            }

            return tokens;
        }
    }
}
