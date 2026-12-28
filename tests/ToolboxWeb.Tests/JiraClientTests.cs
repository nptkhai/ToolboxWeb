using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>What the Jira client really sends, to a made-up Jira on this computer.</summary>
public sealed class JiraClientTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _address;
    private readonly List<JsonElement> _bodies = [];
    private Func<string, JsonElement, (int Status, string Body)> _answer = (_, _) => (200, """{"total":0,"issues":[]}""");

    public JiraClientTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        _listener.Prefixes.Add(_address + "/");
        _listener.Start();
        _ = ServeAsync();
    }

    public void Dispose() => _listener.Close();

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                var text = await new StreamReader(context.Request.InputStream).ReadToEndAsync();
                var body = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
                if (text.Length > 0)
                {
                    _bodies.Add(body);
                }

                var (status, answer) = _answer(context.Request.HttpMethod + " " + context.Request.Url!.PathAndQuery, body);
                context.Response.StatusCode = status;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
                context.Response.Close();
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
        {
            // Closed by the test.
        }
    }

    [Fact]
    public async Task Only_a_strict_search_has_jira_check_the_query()
    {
        var jira = JiraClient.WithToken(_address, "made-up");
        await jira.SearchWorkAsync("status = x", 10, null, strict: true);
        await jira.SearchWorkAsync("status = x", 10);
        await jira.CountIssuesAsync("status = x");
        Assert.Equal([true, false, false], _bodies.Select(x => x.GetProperty("validateQuery").GetBoolean()));
    }

    [Fact]
    public async Task A_jira_with_one_estimate_gets_the_original_alone()
    {
        _answer = (_, body) => body.GetProperty("fields").TryGetProperty("timetracking", out var time) && time.TryGetProperty("remainingEstimate", out var _)
            ? (400, """{"errorMessages":[],"errors":{"timetracking":"Setting both Original and Remaining Estimate is not supported in Legacy Mode."}}""")
            : (204, string.Empty);
        var jira = JiraClient.WithToken(_address, "made-up");
        await jira.UpdatePlanAsync("A-1", new JiraPlanUpdate(true, "2026-12-29", 30, 0));
        await jira.UpdatePlanAsync("A-2", new JiraPlanUpdate(true, "2026-12-30", 60, 0));

        // Refused once, sent again with the date, and remembered for the next issue.
        Assert.Equal(["30m/30m", "30m/", "60m/"], _bodies.Select(x => x.GetProperty("fields").GetProperty("timetracking"))
            .Select(x => x.GetProperty("originalEstimate").GetString() + "/" + (x.TryGetProperty("remainingEstimate", out var left) ? left.GetString() : string.Empty)));
        Assert.All(_bodies, x => Assert.StartsWith("2026-12-", x.GetProperty("fields").GetProperty("duedate").GetString()));
    }

    [Fact]
    public async Task A_date_jira_refuses_is_still_told()
    {
        _answer = (_, _) => (400, """{"errorMessages":[],"errors":{"duedate":"No such day."}}""");
        var error = await Assert.ThrowsAsync<JiraApiException>(() => JiraClient.WithToken(_address, "made-up").UpdatePlanAsync("A-1", new JiraPlanUpdate(true, "2026-12-29", 30, 0)));
        Assert.Equal(["No such day."], error.JiraMessages);
    }

    [Fact]
    public async Task A_step_that_insists_on_the_title_gets_the_one_the_issue_has()
    {
        _answer = (request, _) => request switch
        {
            "GET /rest/api/2/issue/A-1/transitions?expand=transitions.fields" => (200, """
                {"transitions":[{"id":"801","name":"Dev starts development","to":{"id":"3","name":"In Developing","statusCategory":{"key":"indeterminate"}},
                "fields":{"summary":{"required":true,"name":"Summary"},"duedate":{"required":false,"name":"Due Date"}}},
                {"id":"9","name":"Release","to":{"id":"4","name":"Done","statusCategory":{"key":"done"}},"fields":{"fixVersions":{"required":true,"name":"Fix Version/s"}}}]}
                """),
            "GET /rest/api/2/issue/A-1?fields=summary" => (200, """{"key":"A-1","fields":{"summary":"[HIU] Cập nhật sĩ số"}}"""),
            _ => (204, string.Empty)
        };
        var jira = JiraClient.WithToken(_address, "made-up");
        var options = await jira.GetTransitionsAsync("A-1");
        Assert.True(options[0].NeedsSummary);
        Assert.Empty(options[0].OtherRequired);
        Assert.Equal(["Fix Version/s"], options[1].OtherRequired);

        await jira.TransitionAsync("A-1", options[0].Id, null, options[0].NeedsSummary);
        var body = Assert.Single(_bodies);
        // Only the title: the other boxes of that screen are not touched.
        Assert.Equal(["summary"], body.GetProperty("fields").EnumerateObject().Select(x => x.Name));
        Assert.Equal("[HIU] Cập nhật sĩ số", body.GetProperty("fields").GetProperty("summary").GetString());
    }
}
