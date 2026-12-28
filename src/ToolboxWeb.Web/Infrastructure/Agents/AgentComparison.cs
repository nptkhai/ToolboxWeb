namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>One time the AI worked for an issue: a run of Toolkit, or what followed one message in Claude Code.</summary>
/// <param name="Steps">Of the command ("1,2,3", "3 confirm"); empty for a message without one.</param>
/// <param name="OrderedAt">When the person asked for it.</param>
/// <param name="From">When the AI began; later than the order when it stood in the queue.</param>
/// <param name="To">Null when nothing said how it ended.</param>
/// <param name="Waited">Time in it that the AI waited for an answer.</param>
/// <param name="ByItself">Not asked for by the person: it followed another run.</param>
/// <param name="IsDone">It ended well.</param>
/// <param name="Stray">Files that changed outside the scope meanwhile.</param>
public sealed record AgentTurn(string Key, string Steps, DateTime OrderedAt, DateTime From, DateTime? To, TimeSpan Waited, bool ByItself, bool IsDone, int Stray, double? Cost);

/// <summary>The figures of one issue.</summary>
/// <param name="Turns">How often the AI was set to work; without any, the times are not known.</param>
/// <param name="WaitHours">From the AI being done to the person's next order, and the time it waited for answers.</param>
/// <param name="Repeats">Orders for a step that had been done before.</param>
/// <param name="Agreed">Decisions the person took as proposed.</param>
public sealed record AgentIssueFigures(
    string Key, string Title, string Workflow, DateTime StartedAt, int Turns, double? WaitHours, double? WorkMinutes, int Repeats, int Stray, double? Cost,
    int Questions, int Settled, int Agreed, bool IsCoded, bool IsVerified, int Tests, int TestsDone);

/// <summary>One workflow over its issues. Medians: one issue that lay for weeks must not decide.</summary>
/// <param name="Timed">Issues with runs or sessions, the ones behind the times, the repeats and the files outside.</param>
public sealed record AgentWorkflowFigures(
    string Workflow, int Issues, int Timed, double? WaitHours, double? WorkMinutes, double? Cost, double? Repeats, int Stray, int StrayIssues,
    double? Questions, int Settled, int Agreed, int Coded, int Verified, int Tests, int TestsDone);

/// <summary>
/// Holds the two workflows against each other (docs/AI_WORK_PLAN.md, stage 4). Pure: files and turns
/// in, figures out. A figure nobody measured is null, never zero.
/// </summary>
public static class AgentComparison
{
    /// <summary>So many verified issues on each side before the figures say something.</summary>
    public const int Enough = 10;

    public static AgentIssueFigures Issue(DossierEntry entry, IEnumerable<AgentTurn> turns)
    {
        var d = entry.Dossier;
        var own = turns.Where(x => x.Key == d.Key).OrderBy(x => x.OrderedAt).ToList();
        var costs = own.Where(x => x.Cost is not null).Select(x => x.Cost!.Value).ToList();
        var coded = IsOver(d, d.Flow.Code);
        // Before there is code nobody can have run a test: those would only make both sides look worse.
        var tests = coded ? d.Tests.Where(x => x.Who == "user" && x.State != DossierStates.Skipped).ToList() : [];
        return new AgentIssueFigures(
            d.Key, d.Title, d.Workflow, entry.StartedAt, own.Count, own.Count == 0 ? null : Waits(own).TotalHours, own.Count == 0 ? null : own.Sum(x => x.To is { } to ? Math.Max(0, (to - x.From - x.Waited).TotalMinutes) : 0),
            Repeats(own), own.Sum(x => x.Stray), costs.Count == 0 ? null : costs.Sum(),
            d.Decisions.Count, d.Decisions.Count(x => x.IsSettled), d.Decisions.Count(x => x.IsSettled && x is { Ticked: true, Note.Length: 0 }),
            coded, coded && IsOver(d, d.Flow.Verify), tests.Count, tests.Count(x => x.State is DossierStates.Passed or DossierStates.Failed));
    }

    public static AgentWorkflowFigures Sum(string workflow, IEnumerable<AgentIssueFigures> issues)
    {
        var own = issues.Where(x => x.Workflow == workflow).ToList();
        var timed = own.Where(x => x.Turns > 0).ToList();
        var asked = own.Where(x => x.Settled > 0 || x.Questions > 0 || x.IsCoded).ToList();
        return new AgentWorkflowFigures(
            workflow, own.Count, timed.Count, Median(timed.Select(x => x.WaitHours)), Median(timed.Select(x => x.WorkMinutes)), Median(timed.Select(x => x.Cost)),
            timed.Count == 0 ? null : timed.Average(x => x.Repeats), timed.Sum(x => x.Stray), timed.Count(x => x.Stray > 0),
            Median(asked.Select(x => (double?)x.Questions)), own.Sum(x => x.Settled), own.Sum(x => x.Agreed),
            own.Count(x => x.IsCoded), own.Count(x => x.IsVerified), own.Sum(x => x.Tests), own.Sum(x => x.TestsDone));
    }

    /// <summary>What the events of sessions in Claude Code say: from a message of the person to the end of the answer.</summary>
    public static IReadOnlyList<AgentTurn> TurnsOf(IEnumerable<Domain.AgentEvent> events)
    {
        var turns = new List<AgentTurn>();
        foreach (var session in events.GroupBy(x => x.AgentSessionId))
        {
            AgentTurn? open = null;
            foreach (var x in session.OrderBy(x => x.Id))
            {
                switch (x.Kind)
                {
                    case AgentKinds.Prompt:
                        Close(null, false);
                        open = x.IssueKey is null ? null : new AgentTurn(x.IssueKey, x.Text, x.At, x.At, null, TimeSpan.Zero, false, false, 0, null);
                        break;
                    case AgentKinds.Ask when open is not null:
                        open = open with { Waited = open.Waited + TimeSpan.FromMilliseconds(x.DurationMs ?? 0) };
                        break;
                    case AgentKinds.Stop or AgentKinds.Failed or AgentKinds.Interrupt or AgentKinds.End:
                        Close(x.At, x.Kind == AgentKinds.Stop);
                        break;
                }
            }

            Close(null, false);

            void Close(DateTime? at, bool done)
            {
                if (open is not null)
                {
                    turns.Add(open with { To = at, IsDone = done });
                    open = null;
                }
            }
        }

        return turns;
    }

    private static TimeSpan Waits(List<AgentTurn> turns)
    {
        var sum = turns.Aggregate(TimeSpan.Zero, (all, x) => all + x.Waited);
        for (var i = 1; i < turns.Count; i++)
        {
            if (!turns[i].ByItself && turns[i - 1].To is { } ended && turns[i].OrderedAt > ended)
            {
                sum += turns[i].OrderedAt - ended;
            }
        }

        return sum;
    }

    // "1,2,3" are three steps, "3 confirm" is one of its own. A step that failed and is started again is no repeat.
    private static int Repeats(List<AgentTurn> turns)
    {
        var done = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var turn in turns.Where(x => x.Steps.Length > 0))
        {
            var steps = turn.Steps.Split(',');
            count += steps.Any(done.Contains) ? 1 : 0;
            if (turn.IsDone)
            {
                done.UnionWith(steps);
            }
        }

        return count;
    }

    private static bool IsOver(Dossier d, int step) => d.StateOf(step) is DossierStates.Done or DossierStates.Skipped;

    private static double? Median(IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToList();
        return sorted.Count == 0 ? null : (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    }
}
