using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Writing a plan (Services/JiraScheduleService.cs): the due date and the first estimate of an issue.
public sealed partial class JiraClient
{
    // This Jira keeps one estimate for both (its "legacy mode" of time tracking) and refuses to be sent two.
    private bool _oneEstimate;

    public async Task UpdatePlanAsync(string issueKey, JiraPlanUpdate update, CancellationToken cancellationToken = default)
    {
        if (update.EstimateMinutes is null || _oneEstimate)
        {
            await PutPlanAsync(issueKey, update, withRemaining: false, cancellationToken);
            return;
        }

        try
        {
            await PutPlanAsync(issueKey, update, withRemaining: true, cancellationToken);
        }
        catch (JiraApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            // Nothing of a refused change is written. Jira's words depend on the person's language, so
            // the other form is simply tried; when something else is wrong it is refused the same way.
            await PutPlanAsync(issueKey, update, withRemaining: false, cancellationToken);
            _oneEstimate = true;
        }
    }

    private async Task PutPlanAsync(string issueKey, JiraPlanUpdate update, bool withRemaining, CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, object?>();
        if (update.SetDueDate)
        {
            fields["duedate"] = update.DueDate;
        }

        if (update.EstimateMinutes is { } minutes)
        {
            var estimate = new Dictionary<string, string> { ["originalEstimate"] = Minutes(minutes) };
            if (withRemaining)
            {
                // A Jira that keeps two may leave the remaining one empty when only the original is sent.
                estimate["remainingEstimate"] = Minutes(Math.Max(0, minutes - update.SpentMinutes));
            }

            fields["timetracking"] = estimate;
        }

        var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["fields"] = fields });
        await ReadSuccessAsync(await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Put, Url("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey)))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }, cancellationToken));

        static string Minutes(int value) => value.ToString(CultureInfo.InvariantCulture) + "m";
    }
}
