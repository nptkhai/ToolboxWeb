using System.Globalization;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Writing a plan (Services/JiraScheduleService.cs): the due date and the first estimate of an issue.
public sealed partial class JiraClient
{
    public async Task UpdatePlanAsync(string issueKey, JiraPlanUpdate update, CancellationToken cancellationToken = default)
    {
        var fields = new Dictionary<string, object?>();
        if (update.SetDueDate)
        {
            fields["duedate"] = update.DueDate;
        }

        if (update.EstimateMinutes is { } minutes)
        {
            // Both are sent: with the original estimate alone Jira may leave the remaining one empty.
            fields["timetracking"] = new Dictionary<string, string>
            {
                ["originalEstimate"] = Minutes(minutes),
                ["remainingEstimate"] = Minutes(Math.Max(0, minutes - update.SpentMinutes))
            };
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
