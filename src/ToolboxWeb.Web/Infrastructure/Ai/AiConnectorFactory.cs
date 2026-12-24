using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Infrastructure.Ai;

public sealed class AiConnectorFactory(AnthropicConnector anthropic, OpenAiConnector openAi) : IAiConnectorFactory
{
    public IAiConnector Get(string kind) => kind switch
    {
        AiConnectionKinds.Anthropic => anthropic,
        AiConnectionKinds.OpenAi => openAi,
        _ => throw new InvalidOperationException("Unknown AI connection kind " + kind)
    };
}
