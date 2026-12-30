using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>
/// Runs the AI for the person (docs/AI_WORK_PLAN.md, stage 3): copies the files, looks at the whole
/// work folder, starts Claude Code with a guard that answers every tool call, passes its questions
/// to the page, and looks at the folder again afterwards. A few issues at a time, each with copies of
/// the repositories it changes (<see cref="IAgentBranchService"/>); a repository that is used without
/// a copy belongs to one run at a time, and so does an issue.
/// </summary>
public sealed partial class AgentRunWorker(
    IServiceScopeFactory scopes,
    AgentRunProgram program,
    WorkspacePictures pictures,
    AgentRunBackup backup,
    AgentWorkspace workspace,
    AgentHookSetup hooks,
    AgentLive live,
    IAgentNotifier notifier,
    ILogger<AgentRunWorker> logger) : IHostedService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int MaxRemembered = 20;

    private readonly object _lock = new();
    private readonly List<AgentRunOrder> _waiting = [];
    private readonly Dictionary<int, string> _answers = [];
    private readonly List<Active> _active = [];
    private int _parallel = 1;
    private bool _closing;

    /// <summary>Why nothing more is started: "rate_limit", "authentication_failed"…; null while the queue moves.</summary>
    public string? Paused { get; private set; }

    /// <summary>One run while it is not over.</summary>
    internal sealed class Active(AgentRunOrder order)
    {
        public AgentRunOrder Order { get; private set; } = order;
        public Task Work { get; set; } = Task.CompletedTask;

        /// <summary>Another run was at work at some time during this one.</summary>
        public bool IsShared { get; set; }
        public string Token { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        public CancellationTokenSource Stop { get; } = new();
        public string State { get; set; } = AgentRunStates.Preparing;
        public AgentRunOutput Output { get; } = new();
        public List<string> Commands { get; } = [];
        public List<string> Denied { get; } = [];
        public List<(AgentRunRequest Request, TaskCompletionSource<AgentRunReply> Reply)> Requests { get; } = [];
        public bool WasAskedFirst { get; set; }

        /// <summary>Since when the person is waited for; the time before that is in <see cref="Waited"/>.</summary>
        public long? AskedAt { get; set; }
        public TimeSpan Waited { get; set; }
        public AgentRunScope Scope { get; private set; } = ScopeOf(order);

        public void WorkIn(IReadOnlyDictionary<string, string> copies)
        {
            Order = Order with { Copies = copies };
            Scope = ScopeOf(Order);
        }

        private static AgentRunScope ScopeOf(AgentRunOrder order) => new(order.Root, order.Folder,
            order.Scope.Where(x => x.Repo.Length > 0).Select(x => Path.GetFullPath(Path.Combine(order.Copies.GetValueOrDefault(x.Repo) ?? Path.Combine(order.Root, x.Repo), x.Path))).ToHashSet(StringComparer.OrdinalIgnoreCase),
            [Path.GetTempPath()], AgentWorkflow.Of(order.Workflow).HasRoles ? AgentRoles.Dev : null, order.Copies);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // What was running when Toolkit closed did not end by itself.
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var cut = db.AgentRuns.Where(x => x.State != AgentRunStates.Done && x.State != AgentRunStates.Failed && x.State != AgentRunStates.Stopped);
        foreach (var session in await cut.Select(x => x.SessionId).ToListAsync(cancellationToken))
        {
            await CloseSessionAsync(db, session);
        }

        await cut.ExecuteUpdateAsync(x => x.SetProperty(y => y.State, AgentRunStates.Stopped).SetProperty(y => y.Reason, "closed").SetProperty(y => y.EndedAt, DateTime.UtcNow), cancellationToken);
    }

    /// <summary>A program that was ended says no goodbye: without this its last command would look like it still runs.</summary>
    private static Task CloseSessionAsync(ApplicationDbContext db, string session) =>
        db.AgentSessions.Where(x => x.SessionId == session && (x.State == AgentStates.Running || x.State == AgentStates.Asking || x.State == AgentStates.Permission || x.State == AgentStates.Background))
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.State, AgentStates.Stopped));

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task work;
        lock (_lock)
        {
            _closing = true;
            _waiting.Clear();
            _active.ForEach(x => x.Stop.Cancel());
            work = Task.WhenAll(_active.Select(x => x.Work));
        }

        await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken));
    }

    // ------------------------------------------------------------------ what the page asks for

    public void Enqueue(AgentRunOrder order)
    {
        lock (_lock)
        {
            _waiting.Add(order);
            StartNext();
        }

        live.Heard();
    }

    public bool IsBusy(string key)
    {
        lock (_lock)
        {
            return _active.Any(x => x.Order.Key == key) || _waiting.Any(x => x.Key == key);
        }
    }

    /// <summary>A run works in the person's own copy of this repository now.</summary>
    public bool IsWritingIn(string repo)
    {
        lock (_lock)
        {
            return _active.Any(x => x.Order.Whole?.Contains(repo, StringComparer.OrdinalIgnoreCase) == true);
        }
    }

    /// <summary>How many issues are worked on at once; fewer than now lets the running ones end.</summary>
    public void SetParallel(int count)
    {
        lock (_lock)
        {
            _parallel = count;
            StartNext();
        }

        live.Heard();
    }

    /// <summary>Ends a run, or takes it out of the queue. Null stops everything.</summary>
    public async Task StopRunAsync(int? id)
    {
        List<AgentRunOrder> dropped;
        lock (_lock)
        {
            dropped = _waiting.Where(x => id is null || x.Id == id).ToList();
            _waiting.RemoveAll(dropped.Contains);
            _active.Where(x => id is null || x.Order.Id == id).ToList().ForEach(x => x.Stop.Cancel());
        }

        foreach (var order in dropped)
        {
            await SaveAsync(order.Id, x => (x.State, x.EndedAt) = (AgentRunStates.Stopped, DateTime.UtcNow));
        }

        live.Heard();
    }

    /// <summary>Goes on after a limit or a sign-in stopped the queue.</summary>
    public void Resume()
    {
        lock (_lock)
        {
            Paused = null;
            StartNext();
        }

        live.Heard();
    }

    public bool Reply(int run, string request, AgentRunReply reply)
    {
        TaskCompletionSource<AgentRunReply>? waiting;
        lock (_lock)
        {
            waiting = _active.FirstOrDefault(x => x.Order.Id == run)?.Requests.FirstOrDefault(x => x.Request.Id == request).Reply;
        }

        return waiting?.TrySetResult(reply) == true;
    }

    public IReadOnlyList<AgentRunLive> Snapshot()
    {
        lock (_lock)
        {
            return _waiting.Select(x => new AgentRunLive(x.Id, AgentRunStates.Queued, null, string.Empty))
                .Concat(_active.Select(x => new AgentRunLive(x.Order.Id, x.State, x.Requests.FirstOrDefault().Request, x.Output.Answer)))
                .Concat(_answers.Select(x => new AgentRunLive(x.Key, AgentRunStates.Done, null, x.Value)))
                .ToList();
        }
    }

    // ------------------------------------------------------------------ what the running AI asks for

    /// <summary>The run a request belongs to; null for a token that is not, or no longer, one.</summary>
    internal Active? Find(string? token)
    {
        lock (_lock)
        {
            return token is null ? null : _active.FirstOrDefault(x => x.State == AgentRunStates.Running && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(x.Token), System.Text.Encoding.UTF8.GetBytes(token)));
        }
    }

    internal AgentVerdict Judge(Active run, JsonElement body)
    {
        var verdict = AgentRunGuard.Judge(body, run.Scope);
        var input = body.TryGetProperty("tool_input", out var given) && given.ValueKind == JsonValueKind.Object ? given : default;
        lock (_lock)
        {
            if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String)
            {
                run.Commands.Add(command.GetString()!);
            }

            if (verdict.Decision == "deny")
            {
                run.Denied.Add(AgentSignalReader.Describe(body, run.Order.Root));
            }
        }

        return verdict;
    }

    /// <summary>Waits until the person answers. The first question of Step 1 was answered when the run was started.</summary>
    /// <returns>The answer Claude Code expects from its permission tool.</returns>
    internal async Task<JsonObject> AskAsync(Active run, string tool, JsonObject input, CancellationToken cancellationToken)
    {
        var questions = tool == "AskUserQuestion" ? QuestionsOf(input) : [];
        if (questions.Count > 0 && !run.WasAskedFirst && run.Order.Steps.Contains('1') && FirstQuestion().IsMatch(questions[0].Question))
        {
            run.WasAskedFirst = true;
            var said = run.Order.Question.Length > 0 ? run.Order.Question : questions[0].Options.FirstOrDefault(x => x.Label.StartsWith("Không", StringComparison.OrdinalIgnoreCase))?.Label ?? "Không";
            return Allowed(input, new Dictionary<string, string> { [questions[0].Question] = said });
        }

        var text = input["command"]?.ToString() ?? input["file_path"]?.ToString() ?? input.ToJsonString();
        var request = new AgentRunRequest(Guid.NewGuid().ToString("N"), questions, questions.Count > 0 ? string.Empty : tool, questions.Count > 0 ? string.Empty : text, questions.Count > 0 ? string.Empty : AgentRunGuard.Command(tool is "Bash" or "PowerShell" ? text : string.Empty).Reason);
        var reply = new TaskCompletionSource<AgentRunReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            run.AskedAt ??= System.Diagnostics.Stopwatch.GetTimestamp();
            run.Requests.Add((request, reply));
        }

        live.Heard();
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, run.Stop.Token);
            var answer = await reply.Task.WaitAsync(stop.Token);
            if (questions.Count > 0)
            {
                return Allowed(input, answer.Answers);
            }

            if (answer.Allow)
            {
                return Allowed(input, null);
            }

            lock (_lock)
            {
                // Kept with the run, so masked like everything that is kept.
                run.Denied.Add(AgentSignalReader.Describe(JsonSerializer.SerializeToElement(new JsonObject { ["tool_name"] = tool, ["tool_input"] = input.DeepClone() }), run.Order.Root));
            }

            return new JsonObject { ["behavior"] = "deny", ["message"] = "Người dùng từ chối. Không tìm cách khác để làm việc này." + (answer.Note.Length > 0 ? " Lời nhắn: " + answer.Note : string.Empty) };
        }
        finally
        {
            lock (_lock)
            {
                run.Requests.RemoveAll(x => x.Request.Id == request.Id);
                if (run is { Requests.Count: 0, AskedAt: { } since })
                {
                    run.Waited += System.Diagnostics.Stopwatch.GetElapsedTime(since);
                    run.AskedAt = null;
                }
            }

            live.Heard();
        }
    }

    private static JsonObject Allowed(JsonObject input, IReadOnlyDictionary<string, string>? answers)
    {
        var updated = (JsonObject)input.DeepClone();
        if (answers is not null)
        {
            updated["answers"] = new JsonObject(answers.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value)));
        }

        return new JsonObject { ["behavior"] = "allow", ["updatedInput"] = updated };
    }

    private static List<AgentRunQuestion> QuestionsOf(JsonObject input) =>
        (input["questions"] as JsonArray ?? []).OfType<JsonObject>().Select(x => new AgentRunQuestion(
            x["question"]?.ToString() ?? string.Empty, x["header"]?.ToString() ?? string.Empty, x["multiSelect"] is JsonValue many && many.TryGetValue<bool>(out var several) && several,
            (x["options"] as JsonArray ?? []).OfType<JsonObject>().Select(y => new AgentRunOption(y["label"]?.ToString() ?? string.Empty, y["description"]?.ToString() ?? string.Empty)).ToList()))
            .Where(x => x.Question.Length > 0).ToList();

    // ------------------------------------------------------------------ the run itself

    // Under the lock.
    private void StartNext()
    {
        // One that has to wait for an issue or a repository lets the others pass.
        while (!_closing && Paused is null && _active.Count < _parallel && _waiting.FirstOrDefault(x => !_active.Any(y => IsInTheWay(y.Order, x))) is { } order)
        {
            _waiting.Remove(order);
            var run = new Active(order);
            _active.Add(run);
            if (_active.Count > 1)
            {
                _active.ForEach(x => x.IsShared = true);
            }

            run.Work = Task.Run(() => RunAsync(run));
        }
    }

    private static bool IsInTheWay(AgentRunOrder running, AgentRunOrder next) =>
        running.Key == next.Key || (running.Whole ?? []).Intersect(next.Whole ?? [], StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>The issue's own copies: those there are, and those this order needs.</summary>
    private async Task OpenCopiesAsync(Active run)
    {
        using var scope = scopes.CreateScope();
        run.WorkIn(await scope.ServiceProvider.GetRequiredService<IAgentBranchService>().OpenAsync(run.Order.UserId, run.Order.Root, run.Order.Key, run.Order.Split, run.Stop.Token));
    }

    private async Task RunAsync(Active run)
    {
        var order = run.Order;
        var (state, reason) = (AgentRunStates.Failed, (string?)"unknown");
        WorkspacePicture? before = null;
        var copies = string.Empty;
        try
        {
            await SaveAsync(order.Id, x => (x.State, x.StartedAt) = (run.State, DateTime.UtcNow));
            var claude = await program.FindAsync(run.Stop.Token);
            if (!claude.IsReady)
            {
                reason = "program";
                return;
            }

            await OpenCopiesAsync(run);
            order = run.Order;
            copies = backup.Take(order);
            if (order.Steps == "1")
            {
                AgentTemplates.StartIssue(order.Root, order.Folder, AgentWorkflow.Of(order.Workflow), order.Key, order.Sources ?? []);
            }

            before = await pictures.TakeAsync(order.Root, order.Copies, run.Stop.Token);
            live.RunSessions[order.SessionId] = 0;
            await EnterAsync(run, AgentRunStates.Running);
            var output = await ExecuteAsync(run, claude.Path!);
            (state, reason) = ResultOf(run.Output, output);
        }
        catch (OperationCanceledException)
        {
            (state, reason) = (AgentRunStates.Stopped, _closing ? "closed" : null);
        }
        catch (GitWorktreeException ex)
        {
            logger.LogWarning(ex, "A copy of a repository could not be made for a run.");
            reason = "branch";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AiException)
        {
            logger.LogWarning(ex, "A run of the AI could not be done.");
            reason = ex is AiException ? "program" : "files";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A run of the AI ended unexpectedly.");
        }
        finally
        {
            await EndAsync(run, state, reason, before, copies);
        }
    }

    private async Task<CliOutput> ExecuteAsync(Active run, string path)
    {
        using var folder = new CliFolder();
        var settings = folder.Write("settings.json", AgentRunProgram.Settings(hooks.Address, run.Token));
        var server = folder.Write("server.json", AgentRunProgram.ServerSettings(hooks.Address, run.Token));
        var agents = AgentRoles.Json(run.Order.Root, AgentWorkflow.Of(run.Order.Workflow), run.Order.Steps, AgentRunProgram.CopiesText(run.Order)) is { } roles ? folder.Write("agents.json", roles) : null;
        return await CliProcess.RunAsync(path, AgentRunProgram.Arguments(run.Order, settings, server, program.Model, agents), run.Order.Input, run.Order.Root, line =>
        {
            var answer = run.Output.Answer;
            var goOn = run.Output.Read(line);
            if (run.Output.Answer != answer)
            {
                live.Heard();
            }

            return goOn;
        }, run.Stop.Token);
    }

    internal static (string State, string? Reason) ResultOf(AgentRunOutput output, CliOutput program)
    {
        if (output is { HasResult: true, IsError: false, Problem: null })
        {
            return (AgentRunStates.Done, null);
        }

        var said = output.Answer + " " + program.Error;
        return (AgentRunStates.Failed, output.Problem is { } problem and not "unknown" ? problem
            : Limit().IsMatch(said) ? "rate_limit"
            : SignIn().IsMatch(said) ? "authentication_failed"
            : "unknown");
    }

    private async Task EndAsync(Active run, string state, string? reason, WorkspacePicture? before, string copies)
    {
        var order = run.Order;
        AgentRunReport? report = null;
        AgentRunOrder? next = null;
        var isPaused = false;
        lock (_lock)
        {
            // First of all: whoever reads that the run is over finds what the AI said.
            _answers[order.Id] = run.Output.Answer;
            foreach (var old in _answers.Keys.Order().Take(Math.Max(0, _answers.Count - MaxRemembered)).ToList())
            {
                _answers.Remove(old);
            }
        }

        try
        {
            using (var scope = scopes.CreateScope())
            {
                await CloseSessionAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), order.SessionId);
            }

            // Looked at after a stop too: what was changed until then stays changed.
            if (before is not null && !_closing)
            {
                await EnterAsync(run, AgentRunStates.Checking);
                var after = await pictures.TakeAsync(order.Root, order.Copies, CancellationToken.None);
                var changes = WorkspacePictures.Compare(before, after, order.Scope, Path.GetRelativePath(order.Root, order.Folder), run.Commands, run.IsShared);
                report = new AgentRunReport(changes.Where(x => x.Place != "issue").ToList(), run.Denied, copies, after.Repos.Concat(after.Copies).Where(x => x.Value is null).Select(x => x.Key).ToList());
            }

            await SaveAsync(order.Id, x =>
            {
                (x.State, x.Reason, x.EndedAt) = (state, reason, DateTime.UtcNow);
                (x.WaitedSeconds, x.Cost) = ((int)run.Waited.TotalSeconds, run.Output.Cost);
                x.Report = report is null ? null : JsonSerializer.Serialize(report, Json);
            });
            (next, isPaused) = _closing ? (null, false) : await FollowAsync(order, state, report);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "What a run of the AI changed could not be found out.");
            await SaveAsync(order.Id, x => (x.State, x.Reason, x.EndedAt) = (AgentRunStates.Failed, "check", DateTime.UtcNow));
        }
        finally
        {
            lock (_lock)
            {
                // The next one would meet the same wall.
                Paused = reason is "rate_limit" or "authentication_failed" or "billing_error" or "program" ? reason : Paused;
                _active.Remove(run);
                if (next is not null)
                {
                    // Before the others: an issue is brought to where the person is needed before the next one starts.
                    _waiting.Insert(0, next);
                }

                StartNext();
            }

            if (report?.Changes.Any(x => x.Place is "outside" or "rules") == true)
            {
                notifier.Say(new AgentNotice("run.outside", order.Key, order.Key, TimeSpan.Zero));
            }
            else if (isPaused)
            {
                notifier.Say(new AgentNotice("run.paused", order.Key, order.Key, TimeSpan.Zero));
            }

            live.Heard();
        }
    }

    /// <summary>
    /// The order for the next step of a batch when nothing is in the way. A batch that is not at its
    /// end and cannot go on is kept (AgentIssue.TargetStep) and the person is told.
    /// </summary>
    private async Task<(AgentRunOrder? Next, bool IsPaused)> FollowAsync(AgentRunOrder order, string state, AgentRunReport? report)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (await db.AgentIssues.FirstOrDefaultAsync(x => x.UserId == order.UserId && x.IssueKey == order.Key) is not { TargetStep: { } target } choice || AgentWorkflow.IsAsk(order.Steps))
        {
            return (null, false);
        }

        var flow = AgentWorkflow.Of(order.Workflow);
        var entry = workspace.Read(order.Root).Entries.FirstOrDefault(x => x.Dossier.Key == order.Key);
        if (state == AgentRunStates.Done && entry?.Dossier.Workflow == flow.Id && flow.Reached(entry.Dossier, target))
        {
            choice.TargetStep = null;
            await db.SaveChangesAsync();
            return (null, false);
        }

        // A change nobody approved, or a repository that could not be looked at, is for the person first.
        if (state != AgentRunStates.Done || report is null || report.Unread.Count > 0 || report.Changes.Any(x => x.Place is "outside" or "rules") || entry?.Dossier.Workflow != flow.Id
            || flow.Next(entry.Dossier, order.Steps, target) is not { } steps || !flow.Allows(steps) || flow.Approve == steps)
        {
            // Whoever stopped it knows.
            return (null, state != AgentRunStates.Stopped);
        }

        var run = new Domain.AgentRun
        {
            UserId = order.UserId, IssueKey = order.Key, Workflow = flow.Id, Steps = steps, Command = flow.Command(entry.Dossier.Sources, order.Key, steps), State = AgentRunStates.Queued,
            SessionId = Guid.NewGuid().ToString(), QueuedAt = DateTime.UtcNow, Follow = true, ByItself = true
        };
        db.AgentRuns.Add(run);
        await db.SaveChangesAsync();
        return (new AgentRunOrder(run.Id, run.UserId, run.IssueKey, steps, run.Command, string.Empty, run.SessionId, order.Root, entry.Folder, [], flow.Id, entry.Dossier.Sources, order.Whole), false);
    }

    private async Task EnterAsync(Active run, string state)
    {
        lock (_lock)
        {
            run.State = state;
        }

        await SaveAsync(run.Order.Id, x => x.State = state);
        live.Heard();
    }

    private async Task SaveAsync(int id, Action<Domain.AgentRun> change)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (await db.AgentRuns.FirstOrDefaultAsync(x => x.Id == id) is { } row)
        {
            change(row);
            await db.SaveChangesAsync();
        }
    }

    // The question of the workflow's Step 1 (AGENTS.md, "Pre-Intake Question Gate").
    [GeneratedRegex("câu hỏi nào cần kiểm tra thêm", RegexOptions.IgnoreCase)]
    private static partial Regex FirstQuestion();

    [GeneratedRegex(@"(?:usage|session|weekly|rate) limit|limit reached|hit your .{0,20}limit", RegexOptions.IgnoreCase)]
    private static partial Regex Limit();

    [GeneratedRegex(@"not logged in|please run /login|invalid authentication|authentication_error|oauth token", RegexOptions.IgnoreCase)]
    private static partial Regex SignIn();
}
