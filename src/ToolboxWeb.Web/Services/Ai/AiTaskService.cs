using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>What a feature wants to ask, before masking.</summary>
/// <param name="IssueKey">The issue the text is about: its project may be blocked.</param>
/// <param name="Sources">Labels the answer may refer to, and what the page shows for each (AiAnswers).</param>
/// <param name="Notes">What was left out of the text, told in the preview.</param>
public sealed record AiDraft(
    string Feature,
    string Instructions,
    string Content,
    string? IssueKey = null,
    JsonObject? Schema = null,
    IReadOnlyDictionary<string, string>? Sources = null,
    IReadOnlyList<string>? Notes = null);

/// <summary>
/// The one way from a screen to an AI service: prepare (mask and show), then send what was shown.
/// Answers are suggestions; nothing here writes to Jira or to the person's data. Only numbers
/// about a request are kept (Domain/AiRun), never its text.
/// </summary>
public interface IAiTaskService
{
    /// <summary>The rules, after making sure AI is on and the issue's project may be sent. Ask before reading Jira for a draft.</summary>
    Task<AiRules> EnsureAllowedAsync(string? issueKey, CancellationToken cancellationToken = default);

    /// <param name="connectionId">The connection to offer, or null for the one picked for the feature, else the first enabled one.</param>
    Task<AiPreviewView> PrepareAsync(AiDraft draft, int? connectionId = null, CancellationToken cancellationToken = default);

    /// <summary>Sends a preview over the connection the person picked.</summary>
    Task<AiRunView> RunAsync(string? previewId, int connectionId, CancellationToken cancellationToken = default);
}

public sealed class AiTaskService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAiConnectionService connections,
    IAiConnectorFactory connectors,
    AiPreviewStore previews,
    AiRunGate gate,
    IStringLocalizer<SharedResource> localizer,
    ILogger<AiTaskService> logger) : IAiTaskService
{
    public const string OutcomeOk = "ok";
    public const string OutcomeCancelled = "cancelled";

    /// <summary>A model that thinks for long still has to answer within this.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    /// <summary>An agent CLI starts a program first and has more of its own to read.</summary>
    public static readonly TimeSpan CliLimit = TimeSpan.FromMinutes(5);

    public const int MaxContentLength = 60000;

    public async Task<AiPreviewView> PrepareAsync(AiDraft draft, int? connectionId = null, CancellationToken cancellationToken = default)
    {
        var rules = await EnsureAllowedAsync(draft.IssueKey, cancellationToken);
        var enabled = await connections.GetEnabledAsync(cancellationToken);
        var connection = (connectionId is null ? AiConnectionService.ConnectionFor(draft.Feature, rules, enabled) : enabled.FirstOrDefault(x => x.Id == connectionId))
            ?? throw Fail("Ai.NoConnection");

        var redaction = AiRedactor.Redact(draft.Content.Trim());
        if (redaction.Text.Length == 0)
        {
            throw Fail("Ai.ContentEmpty");
        }

        if (redaction.Text.Length > MaxContentLength)
        {
            throw Fail("Ai.ContentTooLong", MaxContentLength);
        }

        var prompt = new AiPrompt(draft.Instructions, redaction.Text, draft.Schema);
        var id = previews.Add(currentUser.UserId, draft.Feature, draft.IssueKey, prompt, draft.Sources ?? NoSources);
        return new AiPreviewView(id, prompt.System, prompt.Content, redaction.Masked, connection.Id, connection.Name, connection.Model, draft.Notes ?? [], connections.AddsOf(connection.Kind));
    }

    public async Task<AiRunView> RunAsync(string? previewId, int connectionId, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var prepared = previews.Get(userId, previewId) ?? throw Fail("Ai.PreviewExpired");
        // Asked again: AI may have been turned off, or the project blocked, since the preview.
        var rules = await EnsureAllowedAsync(prepared.IssueKey, cancellationToken);
        var enabled = await connections.GetEnabledAsync(cancellationToken);
        var connection = enabled.FirstOrDefault(x => x.Id == connectionId) ?? throw Fail("Ai.NoConnection");
        var target = connections.TargetOf(connection);
        if (await AiConnectionService.CountTodayAsync(db, userId, cancellationToken) + gate.Running(userId) >= rules.DailyLimit)
        {
            throw Fail("Ai.DailyLimit", rules.DailyLimit);
        }

        if (!gate.TryEnter(userId, rules.MaxParallel))
        {
            throw Fail("Ai.Busy", rules.MaxParallel);
        }

        var run = new AiRun
        {
            UserId = userId,
            Feature = prepared.Feature,
            ConnectionId = connection.Id,
            ConnectionName = connection.Name,
            ConnectionKind = connection.Kind,
            Model = connection.Model,
            IssueKey = prepared.IssueKey,
            Outcome = OutcomeCancelled,
            CreatedAt = DateTime.UtcNow
        };
        AiRunView view;
        var clock = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(AiConnectionKinds.IsCli(target.Kind) ? CliLimit : Limit);
        try
        {
            var reply = await connectors.Get(target.Kind).RunAsync(target, prepared.Prompt, limit.Token);
            // Counted before the answer is read: an unusable one was paid for too.
            run.Model = Cut(reply.Model, 120);
            run.InputTokens = reply.InputTokens;
            run.OutputTokens = reply.OutputTokens;
            var answer = AiAnswers.Read(prepared.Feature, reply.Text, prepared.Sources);
            run.SuggestedHours = (answer as AiEstimateAnswer)?.Hours;
            run.Outcome = OutcomeOk;
            view = new AiRunView(true, answer is null ? reply.Text : null, answer, null, run.Model, run.InputTokens, run.OutputTokens, (int)clock.ElapsedMilliseconds, AiPricing.Estimate(target.Kind, run.Model, run.InputTokens, run.OutputTokens), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            view = Failed(AiErrorKind.Timeout);
        }
        catch (AiException ex)
        {
            logger.LogWarning("AI request ({Feature}) over a {Kind} connection failed: {Error}", prepared.Feature, target.Kind, ex.Message);
            view = Failed(ex.Kind);
        }
        finally
        {
            run.DurationMs = (int)clock.ElapsedMilliseconds;
            gate.Leave(userId);
            // Also when the person cancelled: the service may have counted it.
            db.AiRuns.Add(run);
            await db.SaveChangesAsync(CancellationToken.None);
        }

        return view with { RunId = run.Id };

        AiRunView Failed(AiErrorKind kind)
        {
            run.Outcome = kind.ToString();
            // The one after it, and from the last one back to the first.
            var next = enabled.SkipWhile(x => x.Id != connection.Id).Skip(1).Concat(enabled).FirstOrDefault(x => x.Id != connection.Id);
            return new AiRunView(false, null, null, connections.MessageOf(kind), connection.Model, 0, 0, (int)clock.ElapsedMilliseconds, null,
                next is null ? null : new AiNextConnection(next.Id, next.Name, next.Model, connections.AddsOf(next.Kind)));
        }
    }

    public async Task<AiRules> EnsureAllowedAsync(string? issueKey, CancellationToken cancellationToken = default)
    {
        var rules = await connections.GetRulesAsync(cancellationToken);
        if (!rules.Enabled)
        {
            throw Fail("Ai.Disabled");
        }

        if (issueKey is not null)
        {
            var project = ProjectOf(issueKey);
            if (rules.BlockedProjects.Contains(project))
            {
                throw Fail("Ai.ProjectBlocked", project);
            }
        }

        return rules;
    }

    private static readonly Dictionary<string, string> NoSources = [];

    /// <summary>"NTTM" of "nttm-12", as the blocked projects are kept.</summary>
    internal static string ProjectOf(string issueKey) => issueKey.Split('-')[0].Trim().ToUpperInvariant();

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}
