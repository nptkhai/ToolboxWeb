using System.Globalization;
using System.Net;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Logging time in the sample Jira (Jira__UseFakeData=true), with WorklogPRO's overtime box. A word
// in the text plays what a real Jira does on a bad day, to see each outcome on the screen:
//   [refuse]     Jira answers 400, nothing is logged
//   [forbid]     Jira answers 403, as for a log of somebody else
//   [silent]     Jira answers 403 without saying why, as it does for a log without a text
//   [lost]       logged, but the answer never arrives
//   [late]       no answer, and the log only shows up ten seconds later
//   [gone]       answered as if it went well the first time, but nothing was logged
//   [noot]       logged, but the overtime box stays empty
//   [keep]       logged, but Jira refuses to delete it again
//   [slow]       logged; deleting it works, but the answer never arrives
public sealed partial class FakeJiraClient
{
    private sealed record SampleLog(string Key, JiraOwnLog Log, string Comment, string Overtime);

    private readonly List<SampleLog> _logs = [];
    private int _logCount;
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

    // One day back, but in DNTUM the account has a role that lifts the limit.
    public Task<Dictionary<string, int>> GetLogDaysBackAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default) =>
        Task.FromResult(issueKeys.Where(x => !x.StartsWith("DNTUM-", StringComparison.OrdinalIgnoreCase)).ToDictionary(x => x, _ => 1, StringComparer.OrdinalIgnoreCase));

    public Task<bool> IsLogCommentRequiredAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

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

        // As the real add-on does: a refusal without a word.
        if (string.IsNullOrWhiteSpace(log.Comment) || Plays("[silent]"))
        {
            throw new JiraApiException(HttpStatusCode.Forbidden, string.Empty);
        }

        if (Plays("[forbid]"))
        {
            throw new JiraApiException(HttpStatusCode.Forbidden, "{\"message\":\"The sample Jira does not let you log for others.\"}");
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
                _logs.Add(new SampleLog(log.IssueKey, new JiraOwnLog((9500 + ++_logCount).ToString(CultureInfo.InvariantCulture), log.Started, log.Seconds), log.Comment, overtime));
                if (log.Remaining == JiraLogRemaining.Zero)
                {
                    _remaining[log.IssueKey] = 0;
                }
            }
        }
    }

    public async Task DeleteWorklogAsync(string issueKey, string worklogId, string remaining, CancellationToken cancellationToken = default)
    {
        await Task.Delay(300, cancellationToken);
        lock (_workLock)
        {
            var log = _logs.FirstOrDefault(x => x.Log.Id == worklogId)
                ?? throw new JiraApiException(HttpStatusCode.NotFound, "{\"errorMessages\":[\"Cannot find worklog.\"],\"errors\":{}}");
            if (log.Comment.Contains("[keep]", StringComparison.OrdinalIgnoreCase))
            {
                throw new JiraApiException(HttpStatusCode.BadRequest, "{\"errorMessages\":[\"The sample Jira keeps this log.\"],\"errors\":{}}");
            }

            _logs.Remove(log);
            if (remaining.EndsWith('m'))
            {
                _remaining[issueKey] = long.Parse(remaining[..^1], CultureInfo.InvariantCulture) * 60;
            }

            if (log.Comment.Contains("[slow]", StringComparison.OrdinalIgnoreCase))
            {
                throw new TaskCanceledException("The sample Jira did not answer.");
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
