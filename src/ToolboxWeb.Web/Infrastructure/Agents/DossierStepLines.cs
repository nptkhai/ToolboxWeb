using System.Globalization;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// The steps of a log without the Workflow Status table, told from its lines in the order they were
/// written: "- 2026-01-02 09:00 Step 3 – Ready for approval. …", "Bước 2 R2 Completed". The last word
/// on a step counts, and a step that is done again puts the ones after it back to the start. A step
/// that is named without a status the reader knows stays unknown.
/// </summary>
internal static partial class DossierStepLines
{
    public static List<DossierStep> Read(MarkdownOutline log, AgentWorkflow flow)
    {
        var found = new SortedDictionary<int, DossierStep>();
        foreach (var line in log.Prose)
        {
            var lead = Lead().Match(line);
            var sentences = SentenceEnd().Split(MarkdownOutline.Plain(line[lead.Length..]));
            for (var i = 0; i < sentences.Length; i++)
            {
                var match = Step().Match(sentences[i]);
                var number = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : int.MaxValue;
                if (number > flow.Last)
                {
                    continue;
                }

                var said = match.Groups[2].Value.Trim().TrimEnd('.');
                var state = StateOf(said, number, flow);
                if (state != DossierStates.Unknown)
                {
                    foreach (var later in found.Keys.Where(x => x > number).ToList())
                    {
                        found.Remove(later);
                    }

                    found[number] = new DossierStep(number, state, said, lead.Groups["at"].Value, string.Join(". ", sentences.Skip(i + 1)).Trim());
                }
                else if (i == 0)
                {
                    // In the middle of a line a step is only spoken of.
                    found.TryAdd(number, new DossierStep(number, state, said, lead.Groups["at"].Value, string.Empty));
                }
            }
        }

        if (found.Values.All(x => x.State == DossierStates.Unknown))
        {
            return [];
        }

        // What comes after the last step the log names has not begun.
        for (var number = found.Keys.Max() + 1; number <= flow.Last; number++)
        {
            found[number] = new DossierStep(number, DossierStates.Pending, string.Empty, string.Empty, string.Empty);
        }

        return [.. found.Values];
    }

    private static string StateOf(string said, int number, AgentWorkflow flow) =>
        // "Step 3 – Approved Scope Lock: None" speaks of the lock, and a heading says nothing.
        said.Length == 0 || said.StartsWith("Approved Scope Lock", StringComparison.OrdinalIgnoreCase) ? DossierStates.Unknown
        : said.StartsWith("chờ duyệt", StringComparison.OrdinalIgnoreCase) ? number <= flow.Plan ? DossierStates.Ready : DossierStates.Pending
        : DossierReader.StepState(said);

    // "## ", "- " and the time of the entry.
    [GeneratedRegex(@"^\s*(?:#{1,6}\s+|[-*]\s+)?\**(?:(?<at>\d{4}-\d\d-\d\d(?:[ T]\d\d:\d\d(?::\d\d)?)?(?:\s*[+-]\d\d:\d\d)?)\**\s*[-–—:|·]?\s*)?")]
    private static partial Regex Lead();

    [GeneratedRegex(@"(?:\.\s+|\s+\|\s+)")]
    private static partial Regex SentenceEnd();

    // One step ("Bước 1,2,3" and "Step 3-5" are orders), with the round it is in: "Bước 3 R2 – …".
    [GeneratedRegex(@"^\**(?:Step|Bước)\s+([0-8])(?![\w.])(?!\s*[-–,/]\s*\d)(?:\s+R\d+\b)?(?:\s*\([^)]*\))?\**\s*[-–—:]?\s*\**(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Step();
}
