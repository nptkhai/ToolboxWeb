using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Statistics (/statistics.html): the signed-in person's own work, counted from what their last
/// sync kept. Jira is read by <see cref="SyncAsync"/> only, which runs when the person presses
/// "Sync"; opening the page, another period and a list never ask Jira.
/// </summary>
public interface IJiraStatisticsService
{
    Task<JiraStatisticsViewModel> GetAsync(string baseUrl, JiraPeriod period, string? scope, CancellationToken cancellationToken = default);

    /// <summary>The rows behind one figure; null when the figure is unknown or nothing was synced.</summary>
    Task<JiraStatItems?> GetItemsAsync(string baseUrl, JiraPeriod period, string? scope, string? metric, string? value, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the years of a period from Jira and keeps them. Only issues that changed since the
    /// last sync are read in full, unless <paramref name="full"/>. False when a sync of this
    /// person is running already. What was kept stays as it was when reading fails.
    /// </summary>
    Task<bool> SyncAsync(JiraSession session, JiraPeriod period, bool full, CancellationToken cancellationToken = default);
}

/// <summary>Which people a sync runs for, and how far it is (GET /Jira/SyncProgress).</summary>
public sealed class JiraStatSyncRuns
{
    private readonly ConcurrentDictionary<string, (int Done, int Total)> _running = new(StringComparer.Ordinal);

    public bool TryStart(string userId) => _running.TryAdd(userId, (0, 0));

    public void Set(string userId, int done, int total) => _running[userId] = (done, total);

    public void Finish(string userId) => _running.TryRemove(userId, out _);

    public (int Done, int Total)? Get(string userId) => _running.TryGetValue(userId, out var value) ? value : null;
}

public sealed class JiraStatisticsService : IJiraStatisticsService
{
    /// <summary>Issues per read, with their history: about two seconds each.</summary>
    private const int BatchSize = 100;
    private const int BatchesAtOnce = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IJiraCatalogService _catalogs;
    private readonly JiraStatSyncRuns _runs;
    private readonly TimeProvider _time;

    public JiraStatisticsService(ApplicationDbContext db, ICurrentUserService currentUser, IJiraCatalogService catalogs, JiraStatSyncRuns runs, TimeProvider time)
    {
        _db = db;
        _currentUser = currentUser;
        _catalogs = catalogs;
        _runs = runs;
        _time = time;
    }

    private DateTime Today => _time.GetUtcNow().UtcDateTime.ToAppTime().Date;

    public async Task<JiraStatisticsViewModel> GetAsync(string baseUrl, JiraPeriod period, string? scope, CancellationToken cancellationToken = default)
    {
        var data = await LoadAsync(baseUrl, period, cancellationToken);
        var scopes = JiraStatistics.Scopes(data.Issues);
        var picked = JiraStatistics.PickScope(scope, scopes);
        return new JiraStatisticsViewModel
        {
            Scope = picked,
            Scopes = scopes,
            MissingYears = data.MissingYears,
            SyncedAt = data.SyncedAt,
            IssueCount = data.IssueCount,
            Figures = data.SyncedAt is null
                ? null
                : new JiraStatistics(data.Issues, period, data.Before, picked, await _catalogs.GetRulesAsync(baseUrl, cancellationToken), Today).Figures()
        };
    }

    public async Task<JiraStatItems?> GetItemsAsync(string baseUrl, JiraPeriod period, string? scope, string? metric, string? value, CancellationToken cancellationToken = default)
    {
        var data = await LoadAsync(baseUrl, period, cancellationToken);
        if (data.SyncedAt is null)
        {
            return null;
        }

        var picked = JiraStatistics.PickScope(scope, JiraStatistics.Scopes(data.Issues));
        var rules = await _catalogs.GetRulesAsync(baseUrl, cancellationToken);
        return new JiraStatistics(data.Issues, period, data.Before, picked, rules, Today).Items(metric, value);
    }

    // ------------------------------------------------------------------ what was kept

    private sealed record Loaded(IReadOnlyList<JiraStatIssue> Issues, JiraPeriod? Before, IReadOnlyList<int> MissingYears, DateTime? SyncedAt, int IssueCount);

    private async Task<Loaded> LoadAsync(string baseUrl, JiraPeriod period, CancellationToken ct)
    {
        var years = SyncYears(period);
        var before = period.Before(Today);
        var wanted = years.Union(before.Years).ToList();
        var rows = await Rows(JiraCatalogService.NormalizeBaseUrl(baseUrl))
            .Where(x => wanted.Contains(x.Year))
            .AsNoTracking()
            .ToListAsync(ct);

        // An issue can be in two years; the later sync knows it better.
        var issues = new Dictionary<string, JiraStatIssue>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.OrderByDescending(x => x.SyncedAt))
        {
            foreach (var issue in Read(row.Data))
            {
                issues.TryAdd(issue.Key, issue);
            }
        }

        var own = rows.Where(x => years.Contains(x.Year)).ToList();
        return new Loaded(
            issues.Values.ToList(),
            before.Years.All(year => rows.Any(x => x.Year == year)) ? before : null,
            years.Where(year => own.All(x => x.Year != year)).ToList(),
            own.Count == 0 ? null : DateTime.SpecifyKind(own.Min(x => x.SyncedAt), DateTimeKind.Utc),
            own.Sum(x => x.IssueCount));
    }

    // A week at the end of December touches a year that has not begun: nothing to read there yet.
    private List<int> SyncYears(JiraPeriod period)
    {
        var begun = period.Years.Where(x => x <= Today.Year).ToList();
        return begun.Count > 0 ? begun : period.Years.ToList();
    }

    private IQueryable<JiraStatSnapshot> Rows(string baseUrl)
    {
        var userId = _currentUser.UserId;
        return _db.JiraStatSnapshots.Where(x => x.UserId == userId && x.BaseUrl == baseUrl);
    }

    private static List<JiraStatIssue> Read(string data)
    {
        try
        {
            return JsonSerializer.Deserialize<List<JiraStatIssue>>(data, Json) ?? [];
        }
        catch (JsonException)
        {
            // A damaged row: the next sync reads everything again.
            return [];
        }
    }

    // ------------------------------------------------------------------ sync

    public async Task<bool> SyncAsync(JiraSession session, JiraPeriod period, bool full, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId;
        if (!_runs.TryStart(userId))
        {
            return false;
        }

        try
        {
            var me = await session.Client.GetMyNameAsync(cancellationToken);
            var done = (await session.Client.GetStatusesAsync(cancellationToken))
                .Where(x => x.Category == "done")
                .Select(x => x.Id)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var year in SyncYears(period))
            {
                await SyncYearAsync(session, userId, me, done, year, full, cancellationToken);
            }

            return true;
        }
        finally
        {
            _runs.Finish(userId);
        }
    }

    private async Task SyncYearAsync(JiraSession session, string userId, string me, IReadOnlySet<string> done, int year, bool full, CancellationToken ct)
    {
        var baseUrl = JiraCatalogService.NormalizeBaseUrl(session.BaseUrl);
        var kept = new Dictionary<string, JiraStatIssue>(StringComparer.OrdinalIgnoreCase);
        if (!full && await Rows(baseUrl).Where(x => x.Year == year).Select(x => x.Data).AsNoTracking().FirstOrDefaultAsync(ct) is { } data)
        {
            kept = Read(data).ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        }

        // The whole list of keys every time: what is not on it any more (deleted, given to somebody
        // else) goes, and Jira's "updated" tells which of the others have to be read again.
        var workTask = session.Client.GetStatRefsAsync(WorkJql(year), withSubtaskCount: false, ct);
        var storyTask = session.Client.GetStatRefsAsync(StoryJql(year), withSubtaskCount: true, ct);
        await Task.WhenAll(workTask, storyTask);
        var split = storyTask.Result.Where(x => x.SubtaskCount > 0).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var refs = workTask.Result
            .Concat(storyTask.Result.Where(x => x.SubtaskCount == 0))
            .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var changed = refs
            .Where(x => !kept.TryGetValue(x.Key, out var old) || old.Updated != x.Updated)
            .Select(x => x.Key)
            .ToList();

        var read = new ConcurrentDictionary<string, JiraStatIssue>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        _runs.Set(userId, 0, changed.Count);
        await Parallel.ForEachAsync(changed.Chunk(BatchSize), new ParallelOptions { MaxDegreeOfParallelism = BatchesAtOnce, CancellationToken = ct }, async (keys, token) =>
        {
            foreach (var issue in await session.Client.GetStatIssuesAsync(keys, me, done, token))
            {
                read[issue.Key] = issue;
            }

            _runs.Set(userId, Interlocked.Add(ref count, keys.Length), changed.Count);
        });

        var reread = changed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var issues = refs
            .Select(x => read.GetValueOrDefault(x.Key) ?? (reread.Contains(x.Key) ? null : kept.GetValueOrDefault(x.Key)))
            .OfType<JiraStatIssue>()
            .ToList();
        foreach (var issue in issues)
        {
            issue.Split = split.Contains(issue.Key);
        }

        await SaveAsync(userId, baseUrl, year, JsonSerializer.Serialize(issues, Json), issues.Count, ct);
    }

    // What is mine and was created, due, finished or moved in the year, or is still open, and
    // everything I logged time on in it.
    private static string WorkJql(int year)
    {
        var (from, to) = Range(year);
        return $"((assignee = currentUser() AND issuetype in subTaskIssueTypes() AND {MineIn(year)}) OR (worklogAuthor = currentUser() AND worklogDate >= \"{from}\" AND worklogDate <= \"{to}\"))";
    }

    // JQL cannot ask for stories without subtasks, so their number comes along.
    private static string StoryJql(int year) => $"(assignee = currentUser() AND issuetype = Story AND {MineIn(year)})";

    private static string MineIn(int year)
    {
        var (from, to) = Range(year);
        var next = new DateTime(year + 1, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"((created >= \"{from}\" AND created < \"{next}\") OR (duedate >= \"{from}\" AND duedate <= \"{to}\")"
            + $" OR status changed DURING (\"{from}\", \"{next}\") OR (worklogDate >= \"{from}\" AND worklogDate <= \"{to}\") OR statusCategory != Done)";
    }

    private static (string From, string To) Range(int year) =>
        (new DateTime(year, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), new DateTime(year, 12, 31).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    // One statement, for the same reason as the catalogs: two pages of a user may save at once.
    private Task<int> SaveAsync(string userId, string baseUrl, int year, string data, int count, CancellationToken ct)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "JiraStatSnapshots" ("UserId", "BaseUrl", "Year", "Data", "IssueCount", "SyncedAt")
            VALUES ({userId}, {baseUrl}, {year}, {data}, {count}, {now})
            ON CONFLICT ("UserId", "BaseUrl", "Year") DO UPDATE SET
                "Data" = excluded."Data", "IssueCount" = excluded."IssueCount", "SyncedAt" = excluded."SyncedAt"
            """, ct);
    }
}
