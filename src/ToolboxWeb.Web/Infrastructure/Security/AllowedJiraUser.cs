using ToolboxWeb.Web.Services;

namespace ToolboxWeb.Web.Infrastructure.Security;

/// <summary>
/// One Jira account in a list of who may use something on the IIS site (Files:AllowedJiraUsers,
/// Ai:AllowedJiraUsers). The address is part of the match because people type it on the sign-in page.
/// </summary>
public sealed class AllowedJiraUser
{
    /// <summary>The Jira address, as typed on the sign-in page (for example https://jira.example.com).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>The Jira user name (not case-sensitive).</summary>
    public string? Username { get; set; }

    /// <summary>
    /// A Jira account matches an entry only when both the Jira address and the user name match,
    /// so someone signing in to another Jira with the same user name is not let in. Entries that
    /// are incomplete or carry an invalid address are skipped.
    /// </summary>
    public static bool IsListed(IEnumerable<AllowedJiraUser?> list, ICurrentUserService user)
    {
        if (!user.IsAuthenticated || !user.IsJiraUser || string.IsNullOrWhiteSpace(user.JiraBaseUrl) || string.IsNullOrWhiteSpace(user.JiraUsername))
        {
            return false;
        }

        foreach (var entry in list)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.BaseUrl) || string.IsNullOrWhiteSpace(entry.Username))
            {
                continue;
            }

            string baseUrl;
            try
            {
                baseUrl = JiraAuthService.NormalizeBaseUrl(entry.BaseUrl);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (string.Equals(baseUrl, user.JiraBaseUrl, StringComparison.OrdinalIgnoreCase)
                && string.Equals(JiraAuthService.NormalizeJiraUsername(entry.Username), user.JiraUsername, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
