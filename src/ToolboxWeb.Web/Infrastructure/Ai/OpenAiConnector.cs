using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Models;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// OpenAI, or a server that speaks the same API at another address (Ollama, LM Studio, vLLM, a
/// company gateway). Uses chat completions, the part of the API those servers share.
/// </summary>
public sealed class OpenAiConnector : IAiConnector
{
    private const string DefaultAddress = "https://api.openai.com/v1";

    public async Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
    {
        var client = new ChatClient(target.Model, Key(target), Options(target));
        var options = new ChatCompletionOptions();
        if (target.Effort is { } effort)
        {
#pragma warning disable OPENAI001 // Marked experimental in the SDK; the field itself is part of the published API.
            options.ReasoningEffortLevel = new ChatReasoningEffortLevel(effort);
#pragma warning restore OPENAI001
        }

        if (prompt.Schema is { } schema)
        {
            options.ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat("answer", BinaryData.FromString(schema.ToJsonString()), jsonSchemaIsStrict: true);
        }

        ChatCompletion completion = await CallAsync(
            async () => (await client.CompleteChatAsync([new SystemChatMessage(prompt.System), new UserChatMessage(prompt.Content)], options, cancellationToken)).Value,
            cancellationToken);
        if (!string.IsNullOrEmpty(completion.Refusal) || completion.FinishReason == ChatFinishReason.ContentFilter)
        {
            throw new AiException(AiErrorKind.Refused);
        }

        var text = string.Concat(completion.Content.Select(x => x.Text));
        if (completion.FinishReason != ChatFinishReason.Stop || string.IsNullOrWhiteSpace(text))
        {
            throw new AiException(AiErrorKind.BadReply);
        }

        return new AiReply(text, string.IsNullOrEmpty(completion.Model) ? target.Model : completion.Model, completion.Usage?.InputTokenCount ?? 0, completion.Usage?.OutputTokenCount ?? 0);
    }

    public async Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        var client = new OpenAIModelClient(Key(target), Options(target));
        var models = await CallAsync(async () => (await client.GetModelsAsync(cancellationToken)).Value, cancellationToken);
        return models.Select(x => new AiModelInfo(x.Id, x.Id)).OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // A server on this network may ask for no key; the SDK still wants a text to send.
    private static ApiKeyCredential Key(AiTarget target) => new(string.IsNullOrEmpty(target.Secret) ? "none" : target.Secret);

    private static OpenAIClientOptions Options(AiTarget target) => new()
    {
        Endpoint = new Uri(target.BaseUrl ?? DefaultAddress),
        RetryPolicy = new ClientRetryPolicy(maxRetries: 1),
        // The service that calls sets the real limit (AiTaskService.Limit); this only has to be longer.
        NetworkTimeout = TimeSpan.FromMinutes(10)
    };

    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (ClientResultException ex)
        {
            var noCredit = ex.Status is 429 or 403 && ex.Message.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase);
            throw new AiException(AiException.FromStatus(ex.Status, noCredit), ex.Status);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException(AiErrorKind.Timeout);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or AggregateException)
        {
            throw new AiException(AiErrorKind.Unreachable);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            // Something answered, but not in the form of this API (a web page, for one).
            throw new AiException(AiErrorKind.BadReply);
        }
    }
}
