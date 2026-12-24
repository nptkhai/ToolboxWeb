using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>
/// The Jira assistant (/assistant.html): a question answered in a few steps. The model gets no
/// tools: in a fixed form it answers, or names what it wants read. Toolkit reads that itself
/// (<see cref="IJiraReadTools"/>, read only), and the result is shown before it is sent with the
/// next step. Every step goes through <see cref="IAiTaskService"/> like any other AI feature.
/// </summary>
public interface IAiAssistantService
{
    /// <summary>Takes a question, in a new conversation when none is given, and answers with the first step to send.</summary>
    Task<AiAssistantStep> AskAsync(string? conversationId, string? question, CancellationToken cancellationToken = default);

    /// <summary>Sends the step the person saw. The answer is the last step, or the next one with what was read.</summary>
    Task<AiAssistantStep> SendAsync(JiraSession session, AiAssistantSendRequest request, CancellationToken cancellationToken = default);

    /// <summary>Forgets a conversation.</summary>
    void End(string? conversationId);

    /// <summary>Whether the steps after the question are sent without a click.</summary>
    Task SetAutoAsync(bool auto, CancellationToken cancellationToken = default);
}

public sealed partial class AiAssistantService(
    IAiTaskService tasks,
    IAiConnectionService connections,
    IJiraReadTools reader,
    AiAssistantStore store,
    ICurrentUserService currentUser,
    IStringLocalizer<SharedResource> localizer) : IAiAssistantService
{
    public const int MaxQuestionLength = 4000;

    /// <summary>How often the model is asked for one question, the answer included.</summary>
    public const int MaxCalls = 6;

    // More than one issue with a long description and all its comments (JiraReadTools); lists are shorter.
    private const int MaxResult = 32000;
    private const int MaxResults = 42000;
    private const int MaxEarlier = 5;
    private const int MaxEarlierAnswer = 1500;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<AiAssistantStep> AskAsync(string? conversationId, string? question, CancellationToken cancellationToken = default)
    {
        var text = (question ?? string.Empty).Trim();
        if (text.Length is 0 or > MaxQuestionLength)
        {
            throw Fail("Ai.Assistant.QuestionLength", MaxQuestionLength);
        }

        await tasks.EnsureAllowedAsync(null, cancellationToken);
        var userId = currentUser.UserId;
        var conversation = conversationId is null ? store.Start(userId) : store.Get(userId, conversationId) ?? throw Fail("Ai.Assistant.Ended");
        return await AloneAsync(conversation, async () =>
        {
            // A question that was stopped half way is asked over: its readings may be what was wrong with it.
            conversation.Turns.RemoveAll(x => x.Answer is null);
            var turn = new AiAssistantTurn { Question = AiRedactor.Redact(text).Text };
            var preview = await PrepareAsync(conversation, turn, cancellationToken);
            conversation.Turns.Add(turn);
            return new AiAssistantStep(conversation.Id, AiAssistantStep.Preview) { Question = turn.Question, Next = preview, CallsLeft = MaxCalls };
        });
    }

    public Task<AiAssistantStep> SendAsync(JiraSession session, AiAssistantSendRequest request, CancellationToken cancellationToken = default)
    {
        var conversation = store.Get(currentUser.UserId, request.ConversationId) ?? throw Fail("Ai.Assistant.Ended");
        return AloneAsync(conversation, async () =>
        {
            var turn = conversation.Turns.LastOrDefault();
            if (turn is null || turn.Answer is not null || request.PreviewId is null || request.PreviewId != conversation.PreviewId)
            {
                throw Fail("Ai.PreviewExpired");
            }

            await EnsureSameRulesAsync(conversation, cancellationToken);
            var run = await tasks.RunAsync(request.PreviewId, request.ConnectionId, cancellationToken);
            if (!run.Ok)
            {
                // The preview stays, so the same step can be sent again or over another connection.
                return new AiAssistantStep(conversation.Id, AiAssistantStep.Failed) { Run = run, CallsLeft = MaxCalls - turn.Calls };
            }

            conversation.ConnectionId = request.ConnectionId;
            var answer = (AiAssistantAnswer)run.Answer!;
            if (answer.Reads.Count > 0 && turn.Calls + 1 < MaxCalls)
            {
                var done = new List<AiReadDone>();
                foreach (var read in answer.Reads)
                {
                    done.Add(await ReadAsync(session, turn, done, read, cancellationToken));
                }

                // Only now: a step cancelled while Jira was read can be sent again as it was.
                turn.Calls++;
                turn.Reads.AddRange(done);
                conversation.PreviewId = null;
                var preview = await PrepareAsync(conversation, turn, cancellationToken);
                return new AiAssistantStep(conversation.Id, AiAssistantStep.Preview) { Run = run with { Answer = null }, Reads = done, Next = preview, CallsLeft = MaxCalls - turn.Calls };
            }

            turn.Calls++;
            var known = KnownKeys(conversation);
            // Small models write "vlum-922" at times.
            var written = AnyCaseKey().Replace(answer.Text, x => known.Contains(x.Value.ToUpperInvariant()) ? x.Value.ToUpperInvariant() : x.Value);
            turn.Answer = written.Length > 0 ? written : localizer["Ai.Assistant.NoAnswer"].Value;
            conversation.PreviewId = null;
            var named = Keys(turn.Answer).ToList();
            return new AiAssistantStep(conversation.Id, AiAssistantStep.Answer)
            {
                Run = run with { Answer = null },
                Text = turn.Answer,
                Keys = named.Where(known.Contains).ToList(),
                UnknownKeys = named.Where(x => !known.Contains(x)).ToList()
            };
        });
    }

    public void End(string? conversationId) => store.End(currentUser.UserId, conversationId);

    public async Task SetAutoAsync(bool auto, CancellationToken cancellationToken = default)
    {
        var rules = await connections.GetRulesAsync(cancellationToken);
        rules.AssistantAuto = auto;
        await connections.SaveRulesAsync(rules, cancellationToken);
    }

    private async Task<AiAssistantStep> AloneAsync(AiConversation conversation, Func<Task<AiAssistantStep>> step)
    {
        if (!await conversation.Step.WaitAsync(0))
        {
            throw Fail("Ai.Assistant.Busy");
        }

        try
        {
            return await step();
        }
        finally
        {
            conversation.Step.Release();
        }
    }

    // A project blocked since then may be in what was already read: that conversation goes no further.
    private async Task EnsureSameRulesAsync(AiConversation conversation, CancellationToken cancellationToken)
    {
        var blocked = string.Join(',', (await tasks.EnsureAllowedAsync(null, cancellationToken)).BlockedProjects.Order(StringComparer.Ordinal));
        conversation.Blocked ??= blocked;
        if (conversation.Blocked != blocked)
        {
            store.End(conversation.UserId, conversation.Id);
            throw Fail("Ai.Assistant.RulesChanged");
        }
    }

    private async Task<AiReadDone> ReadAsync(JiraSession session, AiAssistantTurn turn, IEnumerable<AiReadDone> now, AiRead read, CancellationToken cancellationToken)
    {
        // The model wrote these from masked text, but shown and sent again they pass the mask too.
        var arguments = AiRedactor.Redact(read.Arguments.ToJsonString(Json)).Text;
        if (turn.Reads.Concat(now).Any(x => x.Tool == read.Tool && x.Arguments == arguments))
        {
            return new AiReadDone(read.Tool, arguments, localizer["Ai.Assistant.ReadBefore"].Value, IsError: true);
        }

        var result = await reader.RunAsync(session, read.Tool, read.Arguments, cancellationToken);
        // One issue per line: the person has to read this before it is sent, and the model gets the same.
        return new AiReadDone(read.Tool, arguments, Cut(result.Text.Replace("},{", "},\n{", StringComparison.Ordinal), MaxResult), result.IsError);
    }

    private async Task<AiPreviewView> PrepareAsync(AiConversation conversation, AiAssistantTurn turn, CancellationToken cancellationToken)
    {
        await EnsureSameRulesAsync(conversation, cancellationToken);
        var enabled = await connections.GetEnabledAsync(cancellationToken);
        var connection = conversation.ConnectionId is { } id && enabled.Any(x => x.Id == id) ? conversation.ConnectionId : null;
        var instructions = localizer["Ai.Assistant.Instructions", AiAnswers.MaxReads].Value + " " + localizer["Ai.Instructions.Data"].Value + "\n\n" + localizer["Ai.Assistant.Label.Kinds"].Value + "\n" + ToolList;
        var preview = await tasks.PrepareAsync(new AiDraft(AiFeatures.Assistant, instructions, Content(conversation, turn), null, AiAnswers.AssistantSchema), connection, cancellationToken);
        conversation.PreviewId = preview.Id;
        return preview;
    }

    private string Content(AiConversation conversation, AiAssistantTurn turn)
    {
        var text = new StringBuilder();
        text.Append(localizer["Ai.Assistant.Label.Today"].Value).Append(": ").AppendLine(AppClock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var earlier = conversation.Turns.Where(x => x.Answer is not null).TakeLast(MaxEarlier).ToList();
        foreach (var old in earlier)
        {
            text.AppendLine().Append(localizer["Ai.Assistant.Label.Earlier"].Value).Append(": ").AppendLine(old.Question);
            text.Append(localizer["Ai.Assistant.Label.Answer"].Value).Append(": ").AppendLine(Cut(old.Answer!, MaxEarlierAnswer));
        }

        text.AppendLine().Append(localizer["Ai.Assistant.Label.Question"].Value).Append(": ").AppendLine(turn.Question);

        // The newest results whole; when they are too long together, the oldest give way.
        var room = MaxResults;
        var kept = new string[turn.Reads.Count];
        for (var i = turn.Reads.Count - 1; i >= 0; i--)
        {
            var result = turn.Reads[i].Result;
            kept[i] = result.Length <= room ? result : room > 1000 ? Cut(result, room) + "\n" + localizer["Ai.Assistant.Label.Dropped"].Value : localizer["Ai.Assistant.Label.Dropped"].Value;
            room = Math.Max(0, room - result.Length);
        }

        for (var i = 0; i < kept.Length; i++)
        {
            text.AppendLine().Append("== ").Append(localizer["Ai.Assistant.Label.Read", i + 1, turn.Reads[i].Tool, turn.Reads[i].Arguments].Value).AppendLine(" ==").AppendLine(kept[i]);
        }

        var left = MaxCalls - turn.Calls - 1;
        text.AppendLine().Append(left > 0 ? localizer["Ai.Assistant.Label.Left", left].Value : localizer["Ai.Assistant.Label.Last"].Value);
        return text.ToString().ReplaceLineEndings("\n");
    }

    // Keys the person wrote or Jira gave: a model can make one up, and a link would make it look real.
    private static HashSet<string> KnownKeys(AiConversation conversation) => conversation.Turns
        .SelectMany(x => Keys(x.Question).Concat(x.Reads.Where(r => !r.IsError).SelectMany(r => Keys(r.Result))))
        .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> Keys(string text) => IssueKey().Matches(text).Select(x => x.Value).Distinct(StringComparer.Ordinal);

    // The names the model may use, from the same list the MCP server gives (Infrastructure/Ai/Mcp/McpTools.cs).
    private static readonly string ToolList = string.Join('\n', McpTools.All.Select(x =>
        $"- {x.Name}({string.Join(", ", x.InputSchema["properties"]!.AsObject().Select(p => p.Key))}): {x.Description} "
        + string.Join(' ', x.InputSchema["properties"]!.AsObject().Select(p => p.Value!["description"] is { } about ? $"{p.Key}: {about}" : $"{p.Key}: {string.Join(" | ", p.Value["enum"]!.AsArray().Select(v => (string?)v))}."))));

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length] + "…";

    [GeneratedRegex(@"(?<![\p{L}\p{N}_-])[A-Z][A-Z0-9_]+-[1-9]\d*(?![\p{L}\p{N}_-])", RegexOptions.None, 2000)]
    private static partial Regex IssueKey();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_-])[A-Za-z][A-Za-z0-9_]+-[1-9]\d*(?![\p{L}\p{N}_-])", RegexOptions.None, 2000)]
    private static partial Regex AnyCaseKey();

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}
