using System.Net;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Comments and files written to an issue from its detail, on every Jira screen that has one. Both
/// are sent once, after the person confirmed them, and never again by themselves: when Jira does not
/// answer, the issue is read to see whether it was written, and otherwise the outcome stays unknown.
/// Nothing is changed or deleted from here; that is done in Jira.
/// </summary>
public interface IJiraIssueService
{
    Task<JiraWriteRights> GetRightsAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default);

    /// <summary>Takes no cancellation token: a page closed meanwhile must not leave it half known.</summary>
    Task<JiraWriteResult> CommentAsync(JiraSession session, string userId, string issueKey, string body);

    Task<JiraWriteResult> AttachAsync(JiraSession session, string userId, string issueKey, string name, string mimeType, long length, Func<Stream> open);
}

public sealed class JiraIssueService : IJiraIssueService
{
    /// <summary>Jira's own default for a text field.</summary>
    public const int MaxCommentLength = 32767;

    /// <summary>Jira takes more, but IIS refuses requests over about 28 MB unless it is set up otherwise.</summary>
    public const long MaxFileBytes = 25L * 1024 * 1024;

    public const int MaxNameLength = 200;

    // Jira refuses a file name with one of these.
    private static readonly char[] RefusedInNames = ['\\', '/', '"', '%', ':', '$', '?', '*', '<', '>', '|'];

    private readonly IActivityLogService _activityLog;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly ILogger<JiraIssueService> _logger;
    private readonly TimeSpan[] _lookAfter;

    public JiraIssueService(IActivityLogService activityLog, IStringLocalizer<SharedResource> localizer, ILogger<JiraIssueService> logger)
        : this(activityLog, localizer, logger, [TimeSpan.Zero, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)])
    {
    }

    internal JiraIssueService(IActivityLogService activityLog, IStringLocalizer<SharedResource> localizer, ILogger<JiraIssueService> logger, TimeSpan[] lookAfter)
    {
        _activityLog = activityLog;
        _localizer = localizer;
        _logger = logger;
        _lookAfter = lookAfter;
    }

    public static bool IsValidComment(string? body) => !string.IsNullOrWhiteSpace(body) && Plain(body).Length <= MaxCommentLength;

    /// <summary>The name a file gets in Jira: no path, none of the characters Jira refuses, its extension kept.</summary>
    public static string CleanName(string? name)
    {
        var last = (name ?? string.Empty).Split('/', '\\')[^1];
        var clean = string.Concat(last.Select(ch => char.IsControl(ch) || RefusedInNames.Contains(ch) ? '_' : ch)).Trim(' ', '.');
        if (clean.Length > MaxNameLength)
        {
            var extension = Path.GetExtension(clean);
            extension = extension.Length > 20 ? string.Empty : extension;
            clean = clean[..(MaxNameLength - extension.Length)] + extension;
        }

        return clean.Length == 0 ? "file" : clean;
    }

    public async Task<JiraWriteRights> GetRightsAsync(JiraSession session, string issueKey, CancellationToken cancellationToken = default)
    {
        var rights = await session.Client.GetWriteRightsAsync(issueKey, cancellationToken);
        return rights with { MaxFileBytes = Math.Min(rights.MaxFileBytes, MaxFileBytes) };
    }

    public Task<JiraWriteResult> CommentAsync(JiraSession session, string userId, string issueKey, string body)
    {
        var text = Plain(body);
        return WriteAsync(
            "comment",
            issueKey,
            async () => (await session.Client.GetOwnCommentsAsync(issueKey))
                .Where(x => Plain(x.Body) == text)
                .Select(x => (x.Id, string.Empty))
                .ToList(),
            async () => (await session.Client.AddCommentAsync(issueKey, text), string.Empty),
            found => RecordAsync(userId, issueKey, _localizer["ActivityLog.JiraCommented", issueKey].Value));
    }

    public Task<JiraWriteResult> AttachAsync(JiraSession session, string userId, string issueKey, string name, string mimeType, long length, Func<Stream> open)
    {
        var clean = CleanName(name);
        return WriteAsync(
            "file",
            issueKey,
            async () => (await session.Client.GetOwnAttachmentsAsync(issueKey))
                .Where(x => x.Size == length && string.Equals(x.Name, clean, StringComparison.Ordinal))
                .Select(x => (x.Id, x.Name))
                .ToList(),
            async () =>
            {
                var file = await session.Client.AddAttachmentAsync(issueKey, clean, mimeType, open);
                return (file.Id, file.Name);
            },
            found => RecordAsync(userId, issueKey, _localizer["ActivityLog.JiraFileAttached", found.Name, issueKey].Value));
    }

    /// <summary>
    /// Reads what looks the same already, writes once, and after a try without an answer looks for one
    /// that was not there before.
    /// </summary>
    private async Task<JiraWriteResult> WriteAsync(
        string kind,
        string issueKey,
        Func<Task<List<(string Id, string Name)>>> same,
        Func<Task<(string Id, string Name)>> write,
        Func<(string Id, string Name), Task> record)
    {
        HashSet<string> before;
        try
        {
            before = (await same()).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            // Nothing is sent before Jira has said what is there.
            return new JiraWriteResult { Outcome = JiraWriteResult.Failed, Message = Message(ex) };
        }

        try
        {
            var made = await write();
            await record(made);
            return new JiraWriteResult { Outcome = JiraWriteResult.Created, Id = made.Id, Name = made.Name };
        }
        catch (JiraApiException ex) when ((int)ex.StatusCode < 500 && ex.StatusCode != HttpStatusCode.RequestTimeout)
        {
            _logger.LogWarning("Jira refused a {Kind} on {Issue} ({Status}): {Messages}", kind, issueKey, (int)ex.StatusCode, string.Join(" ", ex.JiraMessages));
            return new JiraWriteResult { Outcome = JiraWriteResult.Failed, Message = Message(ex) };
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Sending a {Kind} to Jira was not answered ({Error}); reading the issue instead.", kind, ex.GetType().Name);
        }

        foreach (var wait in _lookAfter)
        {
            await Task.Delay(wait);
            try
            {
                var found = (await same()).FirstOrDefault(x => !before.Contains(x.Id));
                if (found.Id is not null)
                {
                    await record(found);
                    return new JiraWriteResult { Outcome = JiraWriteResult.Created, Id = found.Id, Name = found.Name };
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read the issue after sending a {Kind} ({Error}).", kind, ex.GetType().Name);
            }
        }

        return new JiraWriteResult { Outcome = JiraWriteResult.Unknown, Message = _localizer["JiraIssue.Write.Unknown"].Value };
    }

    // It is in Jira: a missing entry in the activity list must not read as a failure.
    private async Task RecordAsync(string userId, string issueKey, string text)
    {
        try
        {
            await _activityLog.LogAsync(userId, ActivityActionType.Create, ActivityEntityType.JiraIssue, issueKey, text);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not record what was written to a Jira issue.");
        }
    }

    // Jira keeps line ends its own way.
    private static string Plain(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private string Message(Exception ex) => JiraErrorHelper.ToUserMessage(
        ex,
        _localizer["JiraIssue.Write.Failed"].Value,
        _localizer["Jira.SessionExpired"].Value,
        _localizer["Jira.NotFound"].Value,
        _localizer["JiraIssue.Write.Failed"].Value,
        withJiraMessages: true,
        forbidden: _localizer["Jira.Forbidden"].Value);
}
