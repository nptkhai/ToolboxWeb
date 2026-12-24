using ToolboxWeb.Web.Infrastructure.Security;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>"Ai" section of appsettings, for the IIS site. A desktop needs none of it: AI is its owner's.</summary>
public sealed class AiOptions
{
    /// <summary>The Jira accounts that may use AI. Empty, as shipped: nobody, and nothing of AI shows.</summary>
    public List<AllowedJiraUser> AllowedJiraUsers { get; set; } = [];

    /// <summary>
    /// Addresses of OpenAI-compatible servers a connection may name, exactly as they are entered
    /// (https://ai.example.com/v1). Empty: only Anthropic's and OpenAI's own. The site calls the
    /// address from inside the company network, so a free choice would let anyone reach servers there.
    /// </summary>
    public List<string> AllowedServers { get; set; } = [];

    /// <summary>
    /// Takes API keys over plain http from other computers. Off: such a key could be read on the
    /// way. Only for a site whose https ends at a proxy in front of it.
    /// </summary>
    public bool AllowHttp { get; set; }
}
