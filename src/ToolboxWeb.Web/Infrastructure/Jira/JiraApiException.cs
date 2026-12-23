using System.Net;
using System.Text.Json;

namespace ToolboxWeb.Web.Infrastructure.Jira;

/// <summary>
/// Jira answered with an error status. Keeps the status code and Jira's own messages
/// (<c>errorMessages</c> and the values of <c>errors</c>), so callers do not have to guess them
/// from the text. The message keeps the old form ("Jira API lỗi 400: {body}").
/// </summary>
public sealed class JiraApiException : InvalidOperationException
{
    public JiraApiException(HttpStatusCode statusCode, string body)
        : base("Jira API lỗi " + (int)statusCode + ": " + body)
    {
        StatusCode = statusCode;
        JiraMessages = ReadMessages(body);
    }

    public HttpStatusCode StatusCode { get; }

    public IReadOnlyList<string> JiraMessages { get; }

    private static List<string> ReadMessages(string body)
    {
        var result = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            if (root.TryGetProperty("errorMessages", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                result.AddRange(list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
            }

            // Add-ons answer in their own way: { "message": "…" } or { "error": "…" }.
            foreach (var name in new[] { "message", "error" })
            {
                if (root.TryGetProperty(name, out var single) && single.ValueKind == JsonValueKind.String)
                {
                    result.Add(single.GetString()!);
                }
            }

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                result.AddRange(errors.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.String).Select(x => x.Value.GetString()!));
            }
        }
        catch (JsonException)
        {
            // A short plain sentence is an add-on's message; a page (a proxy, an HTML error) is not.
            if (body.Length <= 300 && !body.Contains('<') && !string.IsNullOrWhiteSpace(body))
            {
                result.Add(body);
            }
        }

        return result.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
    }
}
