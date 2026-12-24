using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Controllers;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Security;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Tests;

/// <summary>AI on the IIS site: nobody by default, listed Jira accounts only, and nothing of the server's own computer.</summary>
public sealed class AiAccessTests : IDisposable
{
    private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly AiOptions _options = new() { AllowedJiraUsers = [new AllowedJiraUser { BaseUrl = "https://jira.test/", Username = "An.Nguyen" }] };

    public AiAccessTests()
    {
        _sqlite.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_sqlite).Options);
        _db.Database.Migrate();
        _db.Database.ExecuteSql($"""INSERT INTO "AspNetUsers" ("Id", "UserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ('an', 'an', 0, 0, 0, 0, 0)""");
    }

    public void Dispose()
    {
        _db.Dispose();
        _sqlite.Dispose();
    }

    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private AiConnectionService Connections(AiAccess access) =>
        new(_db, new TestAccess.JiraPerson(), new AiSecretProtector(_protection), null!, new AiCliPrograms(_ => []), access, new NoOpActivityLogService(), new TestTexts<ToolboxWeb.Web.SharedResource>());

    private static AiConnectionInput Input(string kind, string? address = null) => new() { Name = "x", Kind = kind, BaseUrl = address, Model = "m", Secret = "made-up-key" };

    private static async Task<string> RefusedAsync(Func<Task> work) => (await Assert.ThrowsAsync<AiUserException>(work)).Message;

    [Fact]
    public void As_shipped_nobody_on_a_server_has_it() => Assert.False(TestAccess.Server(new AiOptions()).IsAllowed);

    [Theory]
    [InlineData("https://jira.test", "an.nguyen", true)]
    [InlineData("https://JIRA.test", "AN.Nguyen", true)]
    [InlineData("https://other.test", "an.nguyen", false)]
    [InlineData("https://jira.test", "binh", false)]
    [InlineData(null, "an.nguyen", false)]
    public void Only_a_listed_account_of_the_listed_jira(string? baseUrl, string username, bool allowed) =>
        Assert.Equal(allowed, TestAccess.Server(_options, new TestAccess.JiraPerson { JiraBaseUrl = baseUrl, JiraUsername = username }).IsAllowed);

    [Fact]
    public void Not_a_local_account_a_visitor_or_the_web_copy()
    {
        Assert.False(TestAccess.Server(_options, new TestAccess.JiraPerson { AuthSource = AuthSources.Local }).IsAllowed);
        Assert.False(TestAccess.Server(_options, new TestAccess.JiraPerson { IsAuthenticated = false }).IsAllowed);
        Assert.False(TestAccess.Server(_options, mode: "Web").IsAllowed);
        Assert.True(TestAccess.Server(_options).IsAllowed);
        Assert.True(TestAccess.Desktop().IsAllowed);
    }

    [Fact]
    public void Entries_that_are_not_usable_let_nobody_in()
    {
        var options = new AiOptions { AllowedJiraUsers = [null!, new AllowedJiraUser { Username = "an.nguyen" }, new AllowedJiraUser { BaseUrl = "not an address", Username = "an.nguyen" }, new AllowedJiraUser { BaseUrl = "https://jira.test", Username = " " }] };
        Assert.False(TestAccess.Server(options).IsAllowed);
    }

    [Fact]
    public async Task A_server_takes_api_keys_only()
    {
        var service = Connections(TestAccess.Server(_options));
        foreach (var kind in AiConnectionKinds.Cli)
        {
            Assert.StartsWith("Ai.Validation.Kind", await RefusedAsync(() => service.SaveAsync(Input(kind))));
        }

        Assert.True(await service.SaveAsync(Input(AiConnectionKinds.Anthropic)) > 0);
        Assert.True(await service.SaveAsync(Input(AiConnectionKinds.OpenAi)) > 0);
    }

    [Theory]
    [InlineData("http://192.168.1.20:8000/v1")]
    [InlineData("http://localhost:1023")]
    [InlineData("https://ai.example.com/v2")]
    [InlineData("https://ai.example.com:8443/v1")]
    [InlineData("https://ai.example.com.evil.test/v1")]
    public async Task A_server_calls_no_address_its_administrator_did_not_list(string address)
    {
        _options.AllowedServers = ["https://AI.example.com/v1/"];
        var service = Connections(TestAccess.Server(_options));
        Assert.StartsWith("Ai.TargetNotAllowed", await RefusedAsync(() => service.SaveAsync(Input(AiConnectionKinds.OpenAi, address))));
        Assert.StartsWith("Ai.TargetNotAllowed", await RefusedAsync(() => service.TryAsync(Input(AiConnectionKinds.OpenAi, address))));
        Assert.True(await service.SaveAsync(Input(AiConnectionKinds.OpenAi, "https://ai.example.com/v1/")) > 0);
    }

    [Fact]
    public async Task An_address_taken_off_the_list_stops_working_for_a_saved_connection()
    {
        _options.AllowedServers = ["https://ai.example.com/v1"];
        var service = Connections(TestAccess.Server(_options));
        await service.SaveAsync(Input(AiConnectionKinds.OpenAi, "https://ai.example.com/v1"));
        var saved = Assert.Single(await service.GetEnabledAsync());
        Assert.Equal("made-up-key", service.TargetOf(saved).Secret);
        _options.AllowedServers = [];
        Assert.StartsWith("Ai.TargetNotAllowed", Assert.Throws<AiUserException>(() => service.TargetOf(saved)).Message);
    }

    [Fact]
    public async Task Stored_rules_about_the_computer_mean_nothing_on_a_server()
    {
        var folder = Path.GetTempPath();
        await Connections(TestAccess.Desktop()).SaveRulesAsync(new AiRules { Enabled = true, SourceEnabled = true, SourceFolder = folder, Mcp = new McpRules { Enabled = true } });
        var server = Connections(TestAccess.Server(_options));
        var rules = await server.GetRulesAsync();
        Assert.Equal((true, false, null, false), (rules.Enabled, rules.SourceEnabled, rules.SourceFolder, rules.Mcp.Enabled));

        await server.ChangeRulesAsync(new AiRules { SourceEnabled = true, SourceFolder = folder, DailyLimit = 9 });
        rules = await server.GetRulesAsync();
        Assert.Equal((false, null, 9), (rules.SourceEnabled, rules.SourceFolder, rules.DailyLimit));
    }

    [Theory]
    [InlineData("https", "10.0.0.9", false, true)]
    [InlineData("http", "10.0.0.9", false, false)]
    [InlineData("http", "10.0.0.9", true, true)]
    [InlineData("http", "127.0.0.1", false, true)]
    [InlineData("http", null, false, false)]
    public void Keys_do_not_cross_the_network_unencrypted(string scheme, string? remote, bool allowHttp, bool takes)
    {
        _options.AllowHttp = allowHttp;
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        Assert.Equal(takes, TestAccess.Server(_options).CanTakeKey(context));
        Assert.True(TestAccess.Desktop().CanTakeKey(context));
    }

    // A new action about this computer has to be on this list, and closed on a server.
    [Fact]
    public void What_belongs_to_the_computer_is_closed_on_a_server()
    {
        Assert.True(typeof(McpController).IsDefined(typeof(AiLocalOnlyAttribute)));
        var closed = typeof(AiController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(x => x.IsDefined(typeof(AiLocalOnlyAttribute)))
            .SelectMany(x => x.GetCustomAttributes<HttpMethodAttribute>()).Select(x => x.Template!).Order(StringComparer.Ordinal);
        Assert.Equal(["/Ai/Mcp", "/Ai/McpClient", "/Ai/McpDelete", "/Ai/McpEnabled", "/Ai/McpTool", "/Ai/PickSourceFolder", "/Ai/Programs"], closed);
        foreach (var controller in new[] { typeof(AiController), typeof(AiJiraController), typeof(AiAssistantController), typeof(McpController) })
        {
            Assert.True(controller.IsDefined(typeof(AiAccessRequiredAttribute)), controller.Name);
        }
    }
}
