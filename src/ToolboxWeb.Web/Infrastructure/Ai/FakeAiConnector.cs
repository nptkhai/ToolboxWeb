using System.Text.RegularExpressions;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// Answers without any network, for checking the screens (Ai:UseFakeData, Development only, like
/// Jira:UseFakeData). A key or model with one of these words plays the failure of that name:
/// "bad-key", "no-credit", "limit", "offline", "refuse", "slow" (answers after 20 seconds). Of the
/// agent CLIs, Codex is there and signed in; Claude Code is there but not signed in.
/// </summary>
public sealed partial class FakeAiConnector : IAiConnector, IAiConnectorFactory, IAiCliPrograms
{
    public Task<AiCliProgram?> FindAsync(string kind, CancellationToken cancellationToken) =>
        Task.FromResult<AiCliProgram?>(new AiCliProgram(kind == AiConnectionKinds.CodexCli ? @"C:\Fake\codex.exe" : @"C:\Fake\claude.exe", new Version(1, 2, 3)));

    public async Task<IReadOnlyList<AiCliStatus>> GetStatusAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(AiConnectionKinds.Cli.Select(async kind =>
        {
            var program = await FindAsync(kind, cancellationToken);
            return new AiCliStatus(kind, program!.Path, program.Version.ToString(), kind == AiConnectionKinds.CodexCli);
        }));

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

        if (fields.ContainsKey("reads"))
        {
            // Reads first, then answers from what it was given: the steps of the Jira assistant.
            var found = AnyKey().Match(prompt.Content).Groups[1].Value;
            return found.Length == 0
                ? """{"reads":[{"tool":"jira_search","jql":"assignee = currentUser() AND statusCategory != Done ORDER BY due ASC","key":"","kind":"","contains":"","date":"","limit":3,"finished_days":0},{"tool":"jira_logged_time","jql":"","key":"","kind":"","contains":"","date":"","limit":0,"finished_days":0}],"answer":""}"""
                : $$"""{"reads":[],"answer":"(Mẫu) Việc cần làm trước:\n- {{found}}: gần hạn nhất.\n- FAKE-1: mã này không có thật."}""";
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

    [GeneratedRegex(@"""key"":""([A-Z][A-Z0-9]*-\d+)""")]
    private static partial Regex AnyKey();

    [GeneratedRegex(@"^- ([A-Z][A-Z0-9]*-\d+)", RegexOptions.Multiline)]
    private static partial Regex FirstKey();

    public Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(AiTarget target, CancellationToken cancellationToken)
    {
        Fail(target);
        IReadOnlyList<AiModelInfo> models = target.Kind == AiConnectionKinds.Anthropic
            ? [new("claude-opus-5-6", "Claude Opus 5.6"), new("claude-sonnet-5-6", "Claude Sonnet 5.6"), new("claude-haiku-5-5", "Claude Haiku 5.5"), new("claude-limit", "Fake: limit"), new("claude-slow", "Fake: slow"), new("claude-refuse", "Fake: refuse")]
            : [new("fake-large", "fake-large"), new("fake-small", "fake-small"), new("fake-limit", "fake-limit")];
        return Task.FromResult(models);
    }

    private static void Fail(AiTarget target)
    {
        if (target.Kind == AiConnectionKinds.ClaudeCli)
        {
            throw new AiException(AiErrorKind.CliSignedOut);
        }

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
