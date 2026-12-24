using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// Answers without any network, for checking the screens (Ai:UseFakeData, Development only, like
/// Jira:UseFakeData). A key or model with one of these words plays the failure of that name:
/// "bad-key", "no-credit", "limit", "offline", "refuse", "slow" (answers after 20 seconds).
/// </summary>
public sealed partial class FakeAiConnector : IAiConnector, IAiConnectorFactory
{
    public IAiConnector Get(string kind) => this;

    public async Task<AiReply> RunAsync(AiTarget target, AiPrompt prompt, CancellationToken cancellationToken)
    {
        Fail(target);
        if (target.Model.Contains("limit", StringComparison.Ordinal))
        {
            throw new AiException(AiErrorKind.RateLimited, 429);
        }

        if (target.Model.Contains("refuse", StringComparison.Ordinal))
        {
            throw new AiException(AiErrorKind.Refused);
        }

        await Task.Delay(target.Model.Contains("slow", StringComparison.Ordinal) ? 20000 : 400, cancellationToken);
        return new AiReply(Answer(prompt), target.Model, 40 + prompt.Content.Length / 4, 25);
    }

    // An answer in the form that was asked for (Services/Ai/AiAnswers.cs). It names one source that is
    // not in the text ("FAKE-1", "C99"): those must not reach the page.
    private static string Answer(AiPrompt prompt)
    {
        var fields = prompt.Schema?["properties"]?.AsObject();
        if (fields is null)
        {
            return $"(Dữ liệu mẫu) Đã nhận {prompt.Content.Length} ký tự.";
        }

        if (fields.ContainsKey("hours"))
        {
            var key = FirstKey().Match(prompt.Content).Groups[1].Value;
            var hours = 2 + (prompt.Content.Length % 5);
            return $$"""{"hours":{{hours}},"low":{{hours - 1}},"high":{{hours + 3}},"confidence":"medium","reasons":["(Mẫu) Phải sửa cả màn hình và phần lưu dữ liệu.","(Mẫu) Việc tương tự trước đây log gần bằng số này."],"similar":["{{key}}","FAKE-1"]}""";
        }

        return fields.ContainsKey("request")
            ? """{"request":"(Mẫu) Sửa lỗi theo mô tả của issue.","decided":[{"text":"(Mẫu) Đã kiểm tra và đang xử lý.","source":"C1"}],"open":[{"text":"(Mẫu) Chưa rõ cách xử lý khi dữ liệu trống.","source":"C99"}],"next":[{"text":"(Mẫu) Hỏi lại người báo cáo.","source":""}]}"""
            : """{"text":"(Mẫu) Tìm nguyên nhân và sửa lỗi theo mô tả, thử lại trên dữ liệu mẫu."}""";
    }

    [GeneratedRegex(@"^- ([A-Z][A-Z0-9]*-\d+)", RegexOptions.Multiline)]
    private static partial Regex FirstKey();

    public Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        Fail(target);
        IReadOnlyList<AiModelInfo> models = target.Kind == Constants.AiConnectionKinds.Anthropic
            ? [new("claude-opus-5-6", "Claude Opus 5.6"), new("claude-sonnet-5-6", "Claude Sonnet 5.6"), new("claude-haiku-5-5", "Claude Haiku 5.5"), new("claude-limit", "Fake: limit"), new("claude-slow", "Fake: slow"), new("claude-refuse", "Fake: refuse")]
            : [new("fake-large", "fake-large"), new("fake-small", "fake-small"), new("fake-limit", "fake-limit")];
        return Task.FromResult(models);
    }

    private static void Fail(AiTarget target)
    {
        var key = target.Secret ?? string.Empty;
        if (key.Contains("bad-key", StringComparison.Ordinal))
        {
            throw new AiException(AiErrorKind.Unauthorized, 401);
        }

        if (key.Contains("no-credit", StringComparison.Ordinal))
        {
            throw new AiException(AiErrorKind.NoCredit, 400);
        }

        if (key.Contains("offline", StringComparison.Ordinal))
        {
            throw new AiException(AiErrorKind.Unreachable);
        }
    }
}
