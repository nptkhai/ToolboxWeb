using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>The Issue search page (/search.html): anybody's issues, by key, words, filters or JQL. Only reads.</summary>
public interface IJiraSearchService
{
    /// <summary>Null when the request asks for nothing.</summary>
    Task<JiraIssueSearchResult?> SearchAsync(JiraSession session, JiraIssueSearchRequest request, CancellationToken cancellationToken = default);
}

public sealed class JiraSearchService : IJiraSearchService
{
    /// <summary>The most issues one search reads; the page says so when there are more.</summary>
    public const int MaxIssues = 500;

    private static readonly string[] ExtraFields = ["created", JiraWorkIssue.SubTaskTypeField];

    private readonly IJiraWorkService _work;

    public JiraSearchService(IJiraWorkService work)
    {
        _work = work;
    }

    public async Task<JiraIssueSearchResult?> SearchAsync(JiraSession session, JiraIssueSearchRequest request, CancellationToken cancellationToken = default)
    {
        if (JiraSearchQuery.Build(request, AppClock.Today) is not { } query)
        {
            return null;
        }

        var meTask = session.Client.GetMyNameAsync(cancellationToken);
        // A query a person wrote is checked by Jira, which then says what is wrong with it.
        var found = await _work.SearchFirstAsync(session, query.Jql, MaxIssues, ExtraFields, strict: request.Advanced, cancellationToken);
        return new JiraIssueSearchResult
        {
            Issues = found.Issues,
            Total = found.Total,
            Truncated = found.Truncated,
            Limit = MaxIssues,
            Jql = query.Jql,
            ByKey = query.ByKey,
            Me = await meTask,
            Warnings = found.Warnings
        };
    }
}
