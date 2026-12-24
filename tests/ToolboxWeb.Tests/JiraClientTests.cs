using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.Infrastructure.Jira;

namespace ToolboxWeb.Tests;

/// <summary>What the Jira client really sends, to a made-up Jira on this computer.</summary>
public sealed class JiraClientTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _address;
    private readonly List<JsonElement> _bodies = [];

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
                _bodies.Add(JsonDocument.Parse(await new StreamReader(context.Request.InputStream).ReadToEndAsync()).RootElement);
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("""{"total":0,"issues":[]}"""));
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
}
