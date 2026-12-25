using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Ai;

public sealed class AiConnectorFactory(AppModeInfo mode, AnthropicConnector anthropic, OpenAiConnector openAi, CodexCliConnector codex, ClaudeCliConnector claude) : IAiConnectorFactory
{
    public IAiConnector Get(string kind) => kind switch
    {
        AiConnectionKinds.Anthropic => anthropic,
        AiConnectionKinds.OpenAi => openAi,
        // Never on a server: there it would be the server's own sign-in, shared by everyone.
        AiConnectionKinds.CodexCli when mode.IsDesktop => codex,
        AiConnectionKinds.ClaudeCli when mode.IsDesktop => claude,
        _ => throw new InvalidOperationException("Unknown AI connection kind " + kind)
    };
}
