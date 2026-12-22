using System.Globalization;
using System.Net;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Logging time in the sample Jira (Jira__UseFakeData=true), with WorklogPRO's overtime box. A word
// in the text plays what a real Jira does on a bad day, to see each outcome on the screen:
//   [refuse]     Jira answers 400, nothing is logged
//   [lost]       logged, but the answer never arrives
//   [late]       no answer, and the log only shows up ten seconds later
//   [gone]       answered as if it went well the first time, but nothing was logged
//   [noot]       logged, but the overtime box stays empty
public sealed partial class FakeJiraClient
{
    private sealed record SampleLog(string Key, JiraOwnLog Log, string Comment, string Overtime);

    private readonly List<SampleLog> _logs = [];
    private readonly Dictionary<string, long> _remaining = new(StringComparer.OrdinalIgnoreCase);

    public async Task<JiraIssueTime> GetIssueTimeAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var timeline = await GetTimelineAsync(issueKey, cancellationToken);
        lock (_workLock)
        {
            var issue = WorkIssues().First(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase));
            var spent = timeline.Logs.Sum(x => x.Seconds);
            return new JiraIssueTime
            {
                Key = issue.Key,
                EstimateSeconds = issue.EstimateSeconds ?? 0,
                SpentSeconds = spent,
                RemainingSeconds = _remaining.TryGetValue(issue.Key, out var left) ? left : Math.Max(0, (issue.EstimateSeconds ?? 0) - spent),
                Mine = timeline.Logs.Where(x => x.At != DateTime.MinValue)
                    .Select((x, i) => _logs.FirstOrDefault(l => l.Key == issue.Key && l.Log.Started == x.At && l.Log.Seconds == x.Seconds)?.Log
                        ?? new JiraOwnLog((9000 + i).ToString(CultureInfo.InvariantCulture), x.At, x.Seconds))
                    .ToList()
            };
        }
    }

    public Task<List<JiraLogAttribute>?> GetLogAttributesAsync(string issueKey, CancellationToken cancellationToken = default) =>
        Task.FromResult<List<JiraLogAttribute>?>([new JiraLogAttribute(1, "Over Time?", "BOOL", true, "no")]);

    public Task<int?> GetLogDaysBackAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(1);

    public Task<Dictionary<int, string>> GetLogAttributeValuesAsync(string worklogId, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            return Task.FromResult(new Dictionary<int, string> { [1] = _logs.FirstOrDefault(x => x.Log.Id == worklogId)?.Overtime ?? "no" });
        }
    }

    public async Task AddWorklogAsync(JiraNewLog log, CancellationToken cancellationToken = default)
    {
        bool Plays(string word) => log.Comment.Contains(word, StringComparison.OrdinalIgnoreCase);

        await Task.Delay(300, cancellationToken);
        if (Plays("[refuse]"))
        {
            throw new JiraApiException(HttpStatusCode.BadRequest, "{\"errorMessages\":[\"The sample Jira refuses this log.\"],\"errors\":{}}");
        }

        if (Plays("[late]"))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None);
                Add();
            }, CancellationToken.None);
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        if (Plays("[gone]") && PlaysFirst("log:" + log.IssueKey + log.Comment))
        {
            return;
        }

        Add();
        if (Plays("[lost]"))
        {
            throw new TaskCanceledException("The sample Jira did not answer.");
        }

        void Add()
        {
            lock (_workLock)
            {
                var overtime = Plays("[noot]") ? "no" : log.Attributes?.GetValueOrDefault(1) ?? "no";
                _logs.Add(new SampleLog(log.IssueKey, new JiraOwnLog((9500 + _logs.Count).ToString(CultureInfo.InvariantCulture), log.Started, log.Seconds), log.Comment, overtime));
                if (log.Remaining == JiraLogRemaining.Zero)
                {
                    _remaining[log.IssueKey] = 0;
                }
            }
        }
    }

    private IEnumerable<JiraTimelineLog> AddedLogs(JiraWorkIssue issue)
    {
        lock (_workLock)
        {
            return _logs.Where(x => x.Key == issue.Key)
                .Select(x => new JiraTimelineLog { At = x.Log.Started, By = "Sample Jira User", Seconds = x.Log.Seconds, Comment = x.Comment })
                .ToList();
        }
    }

    // What was logged on the Requests screen counts for the hours of the day too.
    private IEnumerable<JiraIssue> LoggedSamples()
    {
        lock (_workLock)
        {
            return _logs.GroupBy(x => x.Key).Select(g => new JiraIssue
            {
                IssueKey = g.Key,
                Type = SubTaskType,
                Worklogs = g.Select(x => new WorklogEntry { Started = x.Log.Started, Seconds = x.Log.Seconds, AuthorName = Username }).ToList()
            }).ToList();
        }
    }
}
