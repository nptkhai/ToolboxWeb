using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;

namespace ToolboxWeb.Tests;

/// <summary>Who has AI, for services under test.</summary>
internal static class TestAccess
{
    public static AiAccess Desktop() => new(Mode("Desktop"), new Fixed<AiOptions>(new AiOptions()), new JiraPerson());

    public static AiAccess Server(AiOptions options, ICurrentUserService? user = null, string mode = "Server") => new(Mode(mode), new Fixed<AiOptions>(options), user ?? new JiraPerson());

    public static AppModeInfo Mode(string mode) =>
        AppModeInfo.Create(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = mode, ["Desktop:DataRoot"] = @"C:\Data" }).Build(), ".");

    /// <summary>Someone signed in with a Jira account.</summary>
    internal sealed class JiraPerson : ICurrentUserService
    {
        public string UserId { get; set; } = "an";
        public string? UserName => UserId;
        public string? DisplayName => UserId;
        public bool IsAuthenticated { get; init; } = true;
        public string AuthSource { get; init; } = AuthSources.Jira;
        public bool IsJiraUser => AuthSource == AuthSources.Jira;
        public string? JiraBaseUrl { get; init; } = "https://jira.test";
        public string? JiraUsername { get; init; } = "an.nguyen";
    }

    private sealed class Fixed<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
