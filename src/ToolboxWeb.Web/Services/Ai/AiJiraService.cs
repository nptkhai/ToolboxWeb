using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>
/// What the Jira screens ask an AI service (docs/AI_PLAN.md, stage 2). Each method only reads Jira
/// and prepares a preview; the page shows it and sends it through POST /Ai/Run. Nothing here
/// writes to Jira. People are named by their part (reporter, assignee, other), not by name.
/// </summary>
public interface IAiJiraService
{
    /// <summary>Hours for a new subtask of a parent, compared with the person's own finished subtasks.</summary>
    Task<AiPreviewView> PrepareEstimateAsync(JiraSession session, string parentKey, string? title, CancellationToken cancellationToken = default);

    /// <summary>What an issue asks, what was agreed, what is open. For a subtask, its parent is read too.</summary>
    Task<AiPreviewView> PrepareSummaryAsync(JiraSession session, string key, CancellationToken cancellationToken = default);

    /// <summary>A text for a work log, from the title and what happened to the subtask.</summary>
    Task<AiPreviewView> PrepareWorklogAsync(JiraSession session, AiWorklogRequest request, CancellationToken cancellationToken = default);

    /// <summary>The estimate of the person's last finished subtasks once more, knowing only what was known when each was made.</summary>
    Task<IReadOnlyList<AiTrialItem>> PrepareTrialAsync(JiraSession session, CancellationToken cancellationToken = default);

    /// <summary>Compares the finished runs of a trial with the logged hours and keeps the outcome.</summary>
    Task<AiEstimateTrial> FinishTrialAsync(JiraSession session, IReadOnlyList<int> runIds, CancellationToken cancellationToken = default);

    /// <summary>Remembers the hours the person created the subtask with, after a suggestion.</summary>
    Task KeepUsedAsync(JiraSession session, int runId, string? estimate, CancellationToken cancellationToken = default);
}

public sealed class AiJiraService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IJiraWorkService work,
    IJiraCatalogService catalogs,
    IAiTaskService tasks,
    IAiConnectionService connections,
    IStringLocalizer<SharedResource> localizer) : IAiJiraService
{
    // The person's newest finished subtasks: enough to find similar work.
    private const int MaxFinished = 300;
    private const int MaxDescription = 12000;
    private const int MaxComments = 20;
    private const int MaxCommentText = 16000;
    private const int ReadsAtOnce = 4;
    private const string FinishedQuery = "issuetype in subTaskIssueTypes() AND assignee = currentUser() AND statusCategory = Done ORDER BY updated DESC";

    public async Task<AiPreviewView> PrepareEstimateAsync(JiraSession session, string parentKey, string? title, CancellationToken cancellationToken = default)
    {
        // Before Jira is read: AI off or a blocked project needs no reading.
        var rules = await tasks.EnsureAllowedAsync(parentKey, cancellationToken);
        var parentTask = work.GetRowAsync(session, parentKey, cancellationToken);
        var detailTask = work.GetIssueAsync(session, parentKey, cancellationToken);
        var finishedTask = work.SearchFirstAsync(session, FinishedQuery, MaxFinished, null, strict: false, cancellationToken);
        await Task.WhenAll(parentTask, detailTask, finishedTask);
        var parent = parentTask.Result ?? throw Fail("Jira.NotFound");
        var finished = finishedTask.Result.Issues.Where(x => IsAllowed(x, rules) && x.Parent != parent.Key);
        var draft = EstimateDraft(AiFeatures.Estimate, title, parent, detailTask.Result, finished, parent.Key, until: null);
        return await tasks.PrepareAsync(await WithSourceAsync(draft, rules, $"{title}\n{parent.Summary}", AiRedactor.PlainText(detailTask.Result.DescriptionHtml), cancellationToken), null, cancellationToken);
    }

    public async Task<AiPreviewView> PrepareSummaryAsync(JiraSession session, string key, CancellationToken cancellationToken = default)
    {
        await tasks.EnsureAllowedAsync(key, cancellationToken);
        var issue = await work.GetRowAsync(session, key, cancellationToken) ?? throw Fail("Jira.NotFound");
        var own = await work.GetIssueAsync(session, key, cancellationToken);
        var text = new AiIssueText(localizer);
        text.Line("Ai.Label.Issue", $"{issue.Key} · {issue.Summary}");
        text.Line("Ai.Label.TypeStatus", $"{issue.IssueType} · {issue.Status}");
        text.Line("Ai.Label.Due", Date(issue.DueDate));
        text.Body(own, issue, MaxDescription, MaxComments, MaxCommentText, until: null);
        if (issue.Subtask && issue.Parent.Length > 0)
        {
            var parent = await work.GetRowAsync(session, issue.Parent, cancellationToken);
            if (parent is not null)
            {
                var detail = await work.GetIssueAsync(session, parent.Key, cancellationToken);
                text.Blank();
                text.Line("Ai.Label.Parent", $"{parent.Key} · {parent.Summary}");
                text.Line("Ai.Label.TypeStatus", $"{parent.IssueType} · {parent.Status}");
                text.Body(detail, parent, MaxDescription, MaxComments, MaxCommentText, until: null);
            }
        }

        return await tasks.PrepareAsync(new AiDraft(AiFeatures.Summary, Instructions("Summary"), text.ToString(), issue.Key, AiAnswers.SummarySchema, text.Sources, text.Notes), null, cancellationToken);
    }

    public async Task<AiPreviewView> PrepareWorklogAsync(JiraSession session, AiWorklogRequest request, CancellationToken cancellationToken = default)
    {
        await tasks.EnsureAllowedAsync(request.Key, cancellationToken);
        var issue = await work.GetRowAsync(session, request.Key!, cancellationToken) ?? throw Fail("Jira.NotFound");
        var timeline = await session.Client.GetTimelineAsync(issue.Key, cancellationToken);
        var text = new AiIssueText(localizer);
        text.Line("Ai.Label.Subtask", issue.Summary);
        text.Line("Ai.Label.Parent", issue.ParentSummary);
        text.Line("Ai.Label.TypeStatus", $"{issue.IssueType} · {issue.Status}");
        text.Line("Ai.Label.LogDay", Date(request.Date));
        text.Line("Ai.Label.LogTime", Short(request.Spent, 20));
        text.List("Ai.Label.Moves", timeline.Moves.TakeLast(15).Select(x => $"{x.At:dd/MM/yyyy HH:mm}: {x.From} → {x.To}"));
        // Only this person's own logs: other people's are not theirs to repeat.
        text.List("Ai.Label.OwnLogs", timeline.Logs
            .Where(x => x.By == session.DisplayName && x.Comment.Trim().Length > 0)
            .TakeLast(5)
            .Select(x => $"{x.At:dd/MM/yyyy}: {Short(x.Comment.ReplaceLineEndings(" "), 300)}"));
        // The dialog starts with the title in the box: that is not something the person wrote.
        text.Blank();
        text.Line("Ai.Label.Typed", request.Text?.Trim() == issue.Summary.Trim() ? null : Short(request.Text, 2000));
        return await tasks.PrepareAsync(new AiDraft(AiFeatures.Worklog, Instructions("Worklog"), text.ToString(), issue.Key, AiAnswers.WorklogSchema), null, cancellationToken);
    }

    public async Task<IReadOnlyList<AiTrialItem>> PrepareTrialAsync(JiraSession session, CancellationToken cancellationToken = default)
    {
        var rules = await tasks.EnsureAllowedAsync(null, cancellationToken);
        var finished = (await work.SearchFirstAsync(session, FinishedQuery, MaxFinished, ["created"], strict: false, cancellationToken)).Issues.Where(x => IsAllowed(x, rules)).ToList();
        var chosen = finished.Where(x => x is { EstimateSeconds: > 0, SpentSeconds: > 0, Created: not null } && x.Parent.Length > 0).Take(AiJiraRules.TrialSize).ToList();
        if (chosen.Count < AiJiraRules.MinTrial)
        {
            throw Fail("Ai.Check20.TooFew", AiJiraRules.MinTrial, chosen.Count);
        }

        var parents = new Dictionary<string, (JiraWorkIssue Issue, JiraIssueDetail Detail)>(StringComparer.OrdinalIgnoreCase);
        foreach (var keys in chosen.Select(x => x.Parent).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(ReadsAtOnce))
        {
            var read = await Task.WhenAll(keys.Select(async key => (Key: key, Issue: await work.GetRowAsync(session, key, cancellationToken), Detail: await work.GetIssueAsync(session, key, cancellationToken))));
            foreach (var (key, issue, detail) in read.Where(x => x.Issue is not null))
            {
                parents[key] = (issue!, detail);
            }
        }

        var items = new List<AiTrialItem>();
        foreach (var issue in chosen.Where(x => parents.ContainsKey(x.Parent)))
        {
            var (parent, detail) = parents[issue.Parent];
            // Only what was known then: work finished, and comments written, before this subtask was made.
            var before = finished.Where(x => x.Key != issue.Key && x.Updated < issue.Created);
            var draft = EstimateDraft(AiFeatures.EstimateTrial, issue.Summary, parent, detail, before, issue.Key, issue.Created);
            items.Add(new AiTrialItem(issue.Key, issue.Summary, issue.EstimateHours ?? 0, issue.LoggedHours, await tasks.PrepareAsync(draft, null, cancellationToken)));
        }

        return items;
    }

    public async Task<AiEstimateTrial> FinishTrialAsync(JiraSession session, IReadOnlyList<int> runIds, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var runs = await db.AiRuns.AsNoTracking()
            .Where(x => x.UserId == userId && runIds.Contains(x.Id) && x.Feature == AiFeatures.EstimateTrial && x.Outcome == AiTaskService.OutcomeOk && x.SuggestedHours != null && x.IssueKey != null)
            .ToListAsync(cancellationToken);
        var connection = (await connections.GetEnabledAsync(cancellationToken)).FirstOrDefault(x => runs.Count > 0 && runs.All(r => r.ConnectionId == x.Id));
        if (connection is null)
        {
            throw Fail("Ai.Check20.NoResult");
        }

        var suggested = runs.GroupBy(x => x.IssueKey!, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Last().SuggestedHours!.Value, StringComparer.OrdinalIgnoreCase);
        var issues = (await work.SearchAsync(session, $"key in ({string.Join(", ", suggested.Keys)})", null, cancellationToken)).Issues;
        var rows = issues.Where(x => x.EstimateHours is > 0 && x.LoggedHours > 0 && suggested.ContainsKey(x.Key))
            .Select(x => (Mine: x.EstimateHours!.Value, Ai: suggested[x.Key], Logged: x.LoggedHours))
            .ToList();
        if (rows.Count == 0)
        {
            throw Fail("Ai.Check20.NoResult");
        }

        var (mine, ai, same, passed) = AiJiraRules.Judge(rows);
        var trial = new AiEstimateTrial(DateTime.UtcNow, connection.Id, connection.Model, rows.Count, mine, ai, same, passed);
        var rules = await connections.GetRulesAsync(cancellationToken);
        rules.EstimateTrial = trial;
        await connections.SaveRulesAsync(rules, cancellationToken);
        return trial;
    }

    public async Task KeepUsedAsync(JiraSession session, int runId, string? estimate, CancellationToken cancellationToken = default)
    {
        var perDay = (await catalogs.GetRulesAsync(session.BaseUrl, cancellationToken)).HoursPerDay;
        if (AiJiraRules.HoursOf(estimate, perDay) is not { } hours)
        {
            return;
        }

        var userId = currentUser.UserId;
        await db.AiRuns.Where(x => x.Id == runId && x.UserId == userId && x.Feature == AiFeatures.Estimate)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.UsedHours, hours), cancellationToken);
    }

    // Not part of the estimate check: today's code already holds the finished work it asks about.
    private async Task<AiDraft> WithSourceAsync(AiDraft draft, AiRules rules, string title, string description, CancellationToken cancellationToken)
    {
        if (!rules.SourceEnabled || rules.SourceFolder is not { } folder)
        {
            return draft;
        }

        var notes = draft.Notes?.ToList() ?? [];
        if (!Directory.Exists(folder))
        {
            return draft with { Notes = [.. notes, localizer["Ai.Note.SourceMissing"].Value] };
        }

        var found = await Task.Run(() => AiSourceFinder.Find(folder, title, description, cancellationToken), cancellationToken);
        if (found.Partial)
        {
            notes.Add(localizer["Ai.Note.SourcePartial"].Value);
        }

        if (found.Pieces.Count == 0)
        {
            return draft with { Notes = [.. notes, localizer["Ai.Note.SourceNone"].Value] };
        }

        notes.Add(localizer["Ai.Note.Source", found.Pieces.Count, string.Join(", ", found.Pieces.Select(x => x.Path))].Value);
        var text = new StringBuilder(draft.Content).Append("\n\n").Append(localizer["Ai.Label.Source"].Value).Append(":\n");
        foreach (var piece in found.Pieces)
        {
            text.Append("\n== ").Append(localizer["Ai.Label.SourcePiece", piece.Path, piece.FirstLine, piece.LastLine, piece.LineCount].Value).Append(" ==\n").Append(piece.Text).Append('\n');
        }

        return draft with { Content = text.ToString(), Notes = notes, Instructions = draft.Instructions + " " + localizer["Ai.Estimate.SourceInstructions"].Value };
    }

    private AiDraft EstimateDraft(string feature, string? title, JiraWorkIssue parent, JiraIssueDetail detail, IEnumerable<JiraWorkIssue> finished, string issueKey, DateTime? until)
    {
        var name = string.IsNullOrWhiteSpace(title) ? parent.Summary : Short(title, 500);
        var similar = AiJiraRules.Similar(name, parent.Project, finished);
        var text = new AiIssueText(localizer);
        text.Line("Ai.Label.Subtask", name);
        text.Line("Ai.Label.Parent", parent.Summary);
        text.Line("Ai.Label.Type", parent.IssueType);
        text.Body(detail, parent, MaxDescription, MaxComments, MaxCommentText, until);
        text.List("Ai.Label.Similar", similar.Select(x => localizer["Ai.Label.SimilarRow", x.Key, x.Summary, Hours(x.EstimateHours), Hours(x.LoggedHours)].Value));
        return new AiDraft(feature, Instructions("Estimate"), text.ToString(), issueKey, AiAnswers.EstimateSchema, similar.ToDictionary(x => x.Key.ToUpperInvariant(), x => x.Key), text.Notes);
    }

    private string Instructions(string feature) => localizer[$"Ai.{feature}.Instructions"].Value + " " + localizer["Ai.Instructions.Data"].Value;

    private static bool IsAllowed(JiraWorkIssue issue, AiRules rules) => !rules.BlockedProjects.Contains(AiTaskService.ProjectOf(issue.Key));

    private static string Hours(decimal? hours) => hours is > 0 ? hours.Value.ToString("0.##", CultureInfo.InvariantCulture) + "h" : "–";

    private static string? Date(string? iso) => DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : null;

    private static string Short(string? value, int length)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length <= length ? text : text[..length] + "…";
    }

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}

/// <summary>Writes an issue as plain labelled text, and remembers what the labels of its comments stand for.</summary>
internal sealed partial class AiIssueText(IStringLocalizer localizer)
{
    private readonly StringBuilder _text = new();
    private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);
    private readonly List<string> _notes = [];
    private int _comments;

    /// <summary>"C1" → "comment of 20/12/2026".</summary>
    public IReadOnlyDictionary<string, string> Sources => _sources;

    /// <summary>What was left out, for the preview.</summary>
    public IReadOnlyList<string> Notes => _notes;

    public void Line(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            _text.Append(localizer[label].Value).Append(": ").AppendLine(value.Trim());
        }
    }

    public void Blank() => _text.AppendLine();

    public void List(string label, IEnumerable<string> items)
    {
        var list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        _text.AppendLine().Append(localizer[label].Value).AppendLine(":");
        list.ForEach(x => _text.Append("- ").AppendLine(x));
    }

    /// <summary>The description, then the newest comments that fit, oldest first.</summary>
    /// <param name="until">Leaves out comments written later.</param>
    public void Body(JiraIssueDetail detail, JiraWorkIssue issue, int maxDescription, int maxComments, int maxCommentText, DateTime? until)
    {
        var description = Read(detail.DescriptionHtml, issue);
        if (description.Length > maxDescription)
        {
            description = description[..maxDescription] + "…";
            _notes.Add(localizer["Ai.Note.DescriptionCut", issue.Key].Value);
        }

        _text.AppendLine().Append(localizer["Ai.Label.Description"].Value).AppendLine(":");
        _text.AppendLine(description.Length > 0 ? description : localizer["Ai.Label.None"].Value);

        var all = detail.Comments.Where(x => until is null || x.Created <= until).OrderBy(x => x.Created).ToList();
        var kept = new List<(JiraIssueComment Comment, string Text)>();
        var room = maxCommentText;
        foreach (var comment in all.AsEnumerable().Reverse())
        {
            var body = Read(comment.BodyHtml, issue);
            if (body.Length == 0)
            {
                continue;
            }

            if (kept.Count == maxComments || (body.Length > room && kept.Count > 0))
            {
                break;
            }

            kept.Add((comment, body.Length > room ? body[..room] + "…" : body));
            room -= body.Length;
        }

        if (kept.Count == 0)
        {
            return;
        }

        var written = all.Count(x => Read(x.BodyHtml, issue).Length > 0);
        if (written > kept.Count)
        {
            _notes.Add(localizer["Ai.Note.CommentsCut", issue.Key, kept.Count, written].Value);
        }

        _text.AppendLine().Append(localizer["Ai.Label.Comments"].Value).AppendLine(":");
        kept.Reverse();
        foreach (var (comment, body) in kept)
        {
            var label = "C" + (++_comments).ToString(CultureInfo.InvariantCulture);
            var day = comment.Created?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "?";
            _sources[label] = localizer["Ai.Source.Comment", day].Value;
            _text.Append('[').Append(label).Append("] ").Append(day).Append(", ").Append(localizer["Ai.Label.Role." + Role(comment, issue)].Value).Append(": ").AppendLine(body);
        }
    }

    // A person mentioned with @ is named by their part too. A picture leaves a mark: many requests
    // are a screenshot only, and without it they would look empty.
    private string Read(string html, JiraWorkIssue issue)
    {
        var text = Mention().Replace(html, m => "@" + localizer["Ai.Label.Role." + Role(WebUtility.HtmlDecode(m.Groups[1].Value).Trim(), issue)].Value);
        text = Picture().Replace(text, m => SmallPicture().IsMatch(m.Value) ? string.Empty : " " + localizer["Ai.Label.Picture"].Value + " ");
        return AiRedactor.PlainText(text);
    }

    private static string Role(JiraIssueComment comment, JiraWorkIssue issue) => Role(comment.Author, issue);

    private static string Role(string person, JiraWorkIssue issue) =>
        person.Length == 0 ? "other"
        : person == issue.Assignee ? "assignee"
        : person == issue.Reporter ? "reporter"
        : "other";

    [GeneratedRegex(@"<a\b[^>]*\bclass=""[^""]*\buser-hover\b[^>]*>(.*?)</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex Mention();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Picture();

    // The smiley and the little icon next to a link.
    [GeneratedRegex(@"\bclass=""[^""]*\b(?:emoticon|rendericon)\b", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex SmallPicture();

    public override string ToString() => _text.ToString().ReplaceLineEndings("\n").Trim();
}
