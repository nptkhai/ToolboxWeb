namespace ToolboxWeb.Web.Infrastructure.Jira;

public static class JiraErrorHelper
{
    public static string ToUserMessage(
        Exception exception,
        string fallback,
        string? sessionExpired = null,
        string? notFound = null,
        string? invalidRequest = null,
        bool withJiraMessages = false,
        string? forbidden = null)
    {
        // Jira's answer is known exactly: decide by its status code, not by digits in the text.
        if (exception is JiraApiException api)
        {
            var code = (int)api.StatusCode;
            var text = code switch
            {
                403 when forbidden is not null => forbidden,
                401 or 403 => sessionExpired ?? fallback,
                404 => notFound ?? fallback,
                400 => invalidRequest ?? fallback,
                _ => fallback
            };
            if (withJiraMessages && code is 401 or 403)
            {
                // The code tells an ended sign-in (401) from a missing permission (403).
                text = text.TrimEnd('.') + " (" + code + ").";
            }

            return withJiraMessages && code is 400 or 401 or 403 or 404 && api.JiraMessages.Count > 0
                ? text + " " + string.Join(" ", api.JiraMessages.Take(2))
                : text;
        }

        var message = exception.Message ?? string.Empty;

        if (message.Contains("401", StringComparison.OrdinalIgnoreCase)
            || message.Contains("403", StringComparison.OrdinalIgnoreCase)
            || message.Contains("xác thực", StringComparison.OrdinalIgnoreCase))
        {
            return sessionExpired ?? fallback;
        }

        if (message.Contains("404", StringComparison.OrdinalIgnoreCase))
        {
            return notFound ?? fallback;
        }

        if (message.Contains("400", StringComparison.OrdinalIgnoreCase))
        {
            return invalidRequest ?? fallback;
        }

        return fallback;
    }
}
