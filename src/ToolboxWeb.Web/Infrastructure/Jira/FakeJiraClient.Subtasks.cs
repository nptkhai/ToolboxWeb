using System.Globalization;
using System.Net;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Creating subtasks in the sample Jira (Jira__UseFakeData=true). A word in the title plays what a
// real Jira does on a bad day, to see each outcome on the screen:
//   [refuse]     Jira answers 400, nothing is created
//   [lost]       created, but the answer never arrives
//   [late]       no answer, and the subtask only shows up ten seconds later
//   [gone]       no answer the first time, and nothing was created
//   [stuck]      created, but the first move to "In Progress" fails
public sealed partial class FakeJiraClient
{
    private readonly HashSet<string> _playedOnce = new(StringComparer.Ordinal);

    public Task<string> GetMyNameAsync(CancellationToken cancellationToken = default) => Task.FromResult(Username);

    public Task<JiraWorkIssue?> GetWorkIssueAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            var issue = WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase));
            if (issue is not null)
            {
                PlayMoved(issue);
            }

            return Task.FromResult(issue is null ? null : Copy(issue));
        }
    }

    public Task<List<JiraSubtaskRef>> GetSubtasksOfAsync(string parentKey, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            return Task.FromResult(WorkIssues()
                .Where(x => string.Equals(x.Parent, parentKey, StringComparison.OrdinalIgnoreCase))
                .Select(x => new JiraSubtaskRef(x.Key, x.Summary, x.Status))
                .ToList());
        }
    }

    public async Task<JiraSubtaskForm> GetSubtaskFormAsync(string parentKey, CancellationToken cancellationToken = default)
    {
        var parent = await GetWorkIssueAsync(parentKey, cancellationToken)
            ?? throw new JiraApiException(HttpStatusCode.NotFound, "{\"errorMessages\":[\"Issue Does Not Exist\"],\"errors\":{}}");
        var priorities = await GetPrioritiesAsync(cancellationToken);
        return new JiraSubtaskForm
        {
            ParentKey = parent.Key,
            ParentSummary = parent.Summary,
            ParentStatus = parent.Status,
            ParentStatusCategory = parent.StatusCategory,
            ParentDueDate = parent.DueDate,
            ParentIsSubtask = parent.Subtask,
            ParentPriorityId = priorities.FirstOrDefault(x => x.Name == parent.Priority)?.Id ?? string.Empty,
            ParentDescription = parent.Summary + ".\n\n*Bước tái hiện*\n# Mở màn hình liên quan.\n# Thực hiện thao tác như mô tả.\n\n!man-hinh-loi.png|thumbnail!",
            Project = parent.Project,
            Subtasks = await GetSubtasksOfAsync(parentKey, cancellationToken),
            IssueTypeId = "10101",
            Fields = ["summary", "issuetype", "customfield_10214", "duedate", "timetracking", "priority", "description", "assignee", "project", "parent"],
            TypeField = "customfield_10214",
            Types = SampleSubTaskTypes.Select((name, i) => new JiraCatalogItem((10200 + i).ToString(CultureInfo.InvariantCulture), name)).ToList(),
            Priorities = priorities,
            DefaultPriorityId = "3",
            // One sample project asks for a field Toolkit cannot fill, to show the "do it in Jira" case.
            OtherRequired = parent.Project == "PSRL" ? ["Fix Version/s"] : []
        };
    }

    public async Task<string> CreateSubtaskAsync(JiraNewSubtask subtask, CancellationToken cancellationToken = default)
    {
        bool Plays(string word) => subtask.Summary.Contains(word, StringComparison.OrdinalIgnoreCase);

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
                AddSubtask(subtask);
            }, CancellationToken.None);
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        if (Plays("[gone]") && PlaysFirst(subtask.Summary))
        {
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        var key = AddSubtask(subtask);
        return Plays("[lost]") ? throw new TaskCanceledException("The sample Jira did not answer.") : key;
    }

    // True once per text: the next try goes well.
    private bool PlaysFirst(string text)
    {
        lock (_workLock)
        {
            return _playedOnce.Add(text);
        }
    }

    private string AddSubtask(JiraNewSubtask subtask)
    {
        lock (_workLock)
        {
            var issues = WorkIssues();
            var parent = issues.First(x => x.Key == subtask.ParentKey);
            var status = SampleStatuses.First(x => x.Name == "To Do");
            var number = issues.Max(x => int.Parse(x.Key[(x.Key.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture)) + 1;
            issues.Add(new JiraWorkIssue
            {
                Key = subtask.Project + "-" + number.ToString(CultureInfo.InvariantCulture),
                Summary = subtask.Summary,
                Project = subtask.Project,
                StatusId = status.Id,
                Status = status.Name,
                StatusCategory = status.Category,
                IssueTypeId = subtask.IssueTypeId,
                IssueType = SubTaskType,
                Subtask = true,
                Priority = GetPrioritiesAsync().Result.FirstOrDefault(x => x.Id == subtask.PriorityId)?.Name ?? "Medium",
                Assignee = subtask.AssignToMe ? "Sample Jira User" : string.Empty,
                AssigneeName = subtask.AssignToMe ? Username : string.Empty,
                CreatorName = Username,
                Reporter = "Sample Jira User",
                DueDate = subtask.DueDate.Length > 0 ? subtask.DueDate : null,
                EstimateSeconds = SampleSeconds(subtask.Estimate),
                Updated = AppClock.Now,
                Created = AppClock.Now,
                Parent = parent.Key,
                ParentSummary = parent.Summary,
                SubtaskCount = 0
            });
            parent.SubtaskCount++;
            return issues[^1].Key;
        }
    }

    // "1d 4h" with the 8-hour days and 5-day weeks of the sample server.
    private static long? SampleSeconds(string estimate)
    {
        var hours = estimate.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Sum(x => int.Parse(x[..^1], CultureInfo.InvariantCulture) * x[^1] switch { 'w' => 40.0, 'd' => 8.0, 'h' => 1.0, _ => 1 / 60.0 });
        return hours > 0 ? (long)Math.Round(hours * 3600) : null;
    }
}
