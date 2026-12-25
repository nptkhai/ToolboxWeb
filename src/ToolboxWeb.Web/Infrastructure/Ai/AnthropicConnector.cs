using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>Claude, through Anthropic's own SDK and always at Anthropic's own address.</summary>
public sealed class AnthropicConnector : IAiConnector
{
    /// <summary>Only the tests send it elsewhere.</summary>
    internal string Address { get; init; } = "https://api.anthropic.com";

    // Room for the thinking of these models, which counts as output too.
    private const int MaxTokens = 16000;

    // Models that may decline a request and that Anthropic can answer with another Claude model
    // in the same call. The reply names the model that really answered.
    private static readonly string[] WithFallback = ["claude-opus-5", "claude-sonnet-5-5", "claude-sonnet-5-6", "claude-fable-5"];

    public async Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
    {
        var client = Open(target);
        var output = new BetaOutputConfig();
        if (target.Effort is { } effort)
        {
            output = output with { Effort = effort switch { "low" => Effort.Low, "medium" => Effort.Medium, "high" => Effort.High, "xhigh" => Effort.Xhigh, _ => Effort.Max } };
        }

        if (prompt.Schema is { } schema)
        {
            output = output with { Format = new BetaJsonOutputFormat { Schema = schema.Deserialize<Dictionary<string, JsonElement>>()! } };
        }

        var request = new MessageCreateParams
        {
            Model = target.Model,
            MaxTokens = MaxTokens,
            System = prompt.System,
            Messages = [new BetaUserMessageParam { Content = prompt.Content }]
        };
        if (target.Effort is not null || prompt.Schema is not null)
        {
            request = request with { OutputConfig = output };
        }

        if (WithFallback.Any(x => target.Model.StartsWith(x, StringComparison.Ordinal)))
        {
            request = request with { Fallbacks = new Default(), Betas = ["server-side-fallback-2026-07-01"] };
        }

        var message = await CallAsync(() => client.Beta.Messages.Create(request, cancellationToken), cancellationToken);
        var stop = message.StopReason?.Raw();
        if (stop == "refusal")
        {
            throw new AiException(AiErrorKind.Refused);
        }

        var text = message.Content.Select(x => x.Value).OfType<BetaTextBlock>().LastOrDefault()?.Text;
        if (stop != "end_turn" || string.IsNullOrWhiteSpace(text))
        {
            throw new AiException(AiErrorKind.BadReply);
        }

        var usage = message.Usage;
        var input = usage.InputTokens + (usage.CacheReadInputTokens ?? 0) + (usage.CacheCreationInputTokens ?? 0);
        return new AiReply(text, message.Model.Raw(), input, usage.OutputTokens);
    }

    public async Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        var client = Open(target);
        var page = await CallAsync(() => client.Models.List(new() { Limit = 100 }, cancellationToken), cancellationToken);
        return page.Items.Select(x => new AiModelInfo(x.ID, x.DisplayName)).ToList();
    }

    // The address and the key are set outright: environment variables of this computer
    // (ANTHROPIC_BASE_URL, ANTHROPIC_AUTH_TOKEN) must not change where the text goes or who pays.
    private AnthropicClient Open(AiTarget target) => new()
    {
        ApiKey = target.Secret,
        AuthToken = null,
        BaseUrl = Address,
        MaxRetries = 1
    };

    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (AnthropicApiException ex)
        {
            var status = (int)ex.StatusCode;
            var noCredit = status is 400 or 403 or 429 && ex.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase);
            throw new AiException(AiException.FromStatus(status, noCredit), status);
        }
        catch (AnthropicIOException)
        {
            throw new AiException(AiErrorKind.Unreachable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException(AiErrorKind.Timeout);
        }
        catch (AnthropicException)
        {
            throw new AiException(AiErrorKind.BadReply);
        }
        catch (JsonException)
        {
            throw new AiException(AiErrorKind.BadReply);
        }
    }
}
