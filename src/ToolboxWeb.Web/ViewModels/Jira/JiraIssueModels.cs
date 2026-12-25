namespace ToolboxWeb.Web.ViewModels.Jira;

// What the detail of an issue shows on every Jira screen besides its text (Content/js/jira-issue-view.js):
// its files, how many comments and files a row has, and what is written to it
// (Controllers/JiraIssueController.cs, Services/JiraIssueService.cs).

/// <summary>A file attached to an issue. The browser reads it through GET /JiraIssue/File?id=, never from Jira itself.</summary>
/// <param name="HasThumbnail">Jira has a small picture of it (GET /JiraIssue/Thumbnail?id=).</param>
public sealed record JiraAttachment(string Id, string Name, long Size, string MimeType, string Author, DateTime? Created, bool HasThumbnail);

/// <summary>A file on its way from Jira to the browser; nothing of it is kept. Dispose it when it is copied.</summary>
public sealed class JiraFileContent(Stream content, IDisposable? owner = null) : IAsyncDisposable
{
    public Stream Content { get; } = content;

    /// <summary>200, 206 (the part a video player asked for) or 416.</summary>
    public int StatusCode { get; init; } = 200;

    /// <summary>What Jira says it is: whoever attached the file chose it, so it is checked before the browser gets it.</summary>
    public string MimeType { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public long? Length { get; init; }

    /// <summary>"bytes 0-99/1657537" with 206.</summary>
    public string? ContentRange { get; init; }

    public async ValueTask DisposeAsync()
    {
        await Content.DisposeAsync();
        owner?.Dispose();
    }
}

/// <summary>What a list row says about an issue nobody opened yet.</summary>
/// <param name="LastOther">The newest comment of somebody else, in the app time zone; null without one.</param>
public sealed record JiraIssueMark(string Key, int Comments, int Files, DateTime? LastOther);

/// <summary>What this account may write to an issue.</summary>
/// <param name="MaxFileBytes">The largest file Toolkit takes; Jira's own limit when that is smaller.</param>
public sealed record JiraWriteRights(bool Comment, bool Attach, long MaxFileBytes);

/// <summary>One of this account's own comments, as typed (Jira wiki text).</summary>
public sealed record JiraOwnComment(string Id, string Body);

/// <summary>Body of POST /JiraIssue/Comment.</summary>
public sealed class JiraCommentRequest
{
    public string? Key { get; set; }
    public string? Body { get; set; }
}

/// <summary>What became of a comment or a file sent to Jira.</summary>
public sealed class JiraWriteResult
{
    /// <summary>It is in Jira.</summary>
    public const string Created = "created";

    /// <summary>Jira refused it; nothing was written.</summary>
    public const string Failed = "failed";

    /// <summary>Jira did not answer and it was not found there: it may still appear. Never sent again by itself.</summary>
    public const string Unknown = "unknown";

    public string Outcome { get; init; } = Failed;
    public string? Message { get; init; }

    /// <summary>The comment's or the file's id in Jira.</summary>
    public string? Id { get; init; }

    /// <summary>The file's name as Jira keeps it.</summary>
    public string? Name { get; init; }
}
