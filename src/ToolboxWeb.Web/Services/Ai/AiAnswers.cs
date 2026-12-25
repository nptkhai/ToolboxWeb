using System.Text.Json;
using System.Text.Json.Nodes;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>Hours suggested for a subtask; Similar only names issues that were in the text sent.</summary>
public sealed record AiEstimateAnswer(decimal Hours, decimal Low, decimal High, string Confidence, IReadOnlyList<string> Reasons, IReadOnlyList<string> Similar);

/// <param name="Source">Where it was read ("comment of 20/12/2026"), or null.</param>
public sealed record AiPoint(string Text, string? Source);

public sealed record AiSummaryAnswer(string Request, IReadOnlyList<AiPoint> Decided, IReadOnlyList<AiPoint> Open, IReadOnlyList<AiPoint> Next);

public sealed record AiWorklogAnswer(string Text);

/// <param name="Tool">A name of McpTools.</param>
/// <param name="Arguments">Only the ones that tool takes, without the empty ones.</param>
public sealed record AiRead(string Tool, JsonObject Arguments);

/// <summary>The assistant wants something read, or answers.</summary>
public sealed record AiAssistantAnswer(IReadOnlyList<AiRead> Reads, string Text);

/// <summary>
/// The form each feature's answer has to have, and reading it. A model can invent a source or an
/// issue key: only those in <c>sources</c> (label → what the page shows) get through.
/// </summary>
public static class AiAnswers
{
    public const decimal MaxHours = 200;
    public const int MaxLogLength = 1000;

    /// <summary>How many readings the assistant can ask for in one step.</summary>
    public const int MaxReads = 3;

    private const int MaxAssistantText = 12000;
    private const int MaxItems = 6;
    private const int MaxTextLength = 600;

    public static readonly JsonObject EstimateSchema = Parse("""
        {"type":"object","additionalProperties":false,"required":["hours","low","high","confidence","reasons","similar"],"properties":{
        "hours":{"type":"number"},"low":{"type":"number"},"high":{"type":"number"},"confidence":{"type":"string","enum":["low","medium","high"]},
        "reasons":{"type":"array","items":{"type":"string"}},"similar":{"type":"array","items":{"type":"string"}}}}
        """);

    public static readonly JsonObject SummarySchema = Parse("""
        {"type":"object","additionalProperties":false,"required":["request","decided","open","next"],"properties":{
        "request":{"type":"string"},
        "decided":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["text","source"],"properties":{"text":{"type":"string"},"source":{"type":"string"}}}},
        "open":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["text","source"],"properties":{"text":{"type":"string"},"source":{"type":"string"}}}},
        "next":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["text","source"],"properties":{"text":{"type":"string"},"source":{"type":"string"}}}}}}
        """);

    public static readonly JsonObject WorklogSchema = Parse("""
        {"type":"object","additionalProperties":false,"required":["text"],"properties":{"text":{"type":"string"}}}
        """);

    // One flat form for every tool: what a tool does not take stays empty (strict schemas need every field).
    public static readonly JsonObject AssistantSchema = Parse("""
        {"type":"object","additionalProperties":false,"required":["reads","answer"],"properties":{
        "reads":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["tool","jql","key","kind","contains","date","limit","finished_days"],"properties":{
        "tool":{"type":"string","enum":["TOOLS"]},"jql":{"type":"string"},"key":{"type":"string"},"kind":{"type":"string"},"contains":{"type":"string"},"date":{"type":"string"},"limit":{"type":"integer"},"finished_days":{"type":"integer"}}}},
        "answer":{"type":"string"}}}
        """.Replace("TOOLS", string.Join("\",\"", McpTools.All.Select(x => x.Name))));

    /// <summary>The answer of a feature that has a form, null for one that answers with plain text. Throws when it is not usable.</summary>
    public static object? Read(string feature, string text, IReadOnlyDictionary<string, string> sources)
    {
        if (feature == AiFeatures.Trial)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(Unwrap(text));
            var root = doc.RootElement;
            return feature switch
            {
                AiFeatures.Estimate or AiFeatures.EstimateTrial => Estimate(root, sources),
                AiFeatures.Summary => new AiSummaryAnswer(Need(root, "request"), Points(root, "decided", sources), Points(root, "open", sources), Points(root, "next", sources)),
                AiFeatures.Assistant => Assistant(root),
                AiFeatures.Worklog => new AiWorklogAnswer(Cut(Need(root, "text"), MaxLogLength)),
                _ => throw new InvalidOperationException("Unknown AI feature " + feature)
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or OverflowException
            || (ex is InvalidOperationException && !ex.Message.StartsWith("Unknown AI", StringComparison.Ordinal)))
        {
            throw new AiException(AiErrorKind.BadReply);
        }
    }

    private static AiEstimateAnswer Estimate(JsonElement root, IReadOnlyDictionary<string, string> sources)
    {
        var hours = root.GetProperty("hours").GetDecimal();
        if (hours is <= 0 or > MaxHours)
        {
            throw new AiException(AiErrorKind.BadReply);
        }

        hours = Round(hours);
        var low = Round(Math.Clamp(root.GetProperty("low").GetDecimal(), 0, hours));
        var high = Round(Math.Clamp(root.GetProperty("high").GetDecimal(), hours, MaxHours * 2));
        var confidence = root.GetProperty("confidence").GetString() is "low" or "medium" or "high" ? root.GetProperty("confidence").GetString()! : "low";
        var similar = Strings(root, "similar").Select(x => x.ToUpperInvariant()).Where(sources.ContainsKey).Distinct().ToList();
        return new AiEstimateAnswer(hours, Math.Min(low, hours), Math.Max(high, hours), confidence, Strings(root, "reasons"), similar);
    }

    private static AiAssistantAnswer Assistant(JsonElement root)
    {
        var reads = root.GetProperty("reads").EnumerateArray()
            .Select(x => (Tool: McpTools.All.FirstOrDefault(t => t.Name == x.GetProperty("tool").GetString()), Fields: x))
            .Where(x => x.Tool is not null)
            .Take(MaxReads)
            .Select(x => new AiRead(x.Tool!.Name, new JsonObject(x.Tool.InputSchema["properties"]!.AsObject()
                .Where(p => x.Fields.TryGetProperty(p.Key, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number && value.ToString() is not ("" or "0"))
                .Select(p => KeyValuePair.Create(p.Key, JsonNode.Parse(x.Fields.GetProperty(p.Key).GetRawText()))))))
            .ToList();
        var text = Cut((root.GetProperty("answer").GetString() ?? string.Empty).Trim(), MaxAssistantText);
        return reads.Count == 0 && text.Length == 0 ? throw new AiException(AiErrorKind.BadReply) : new AiAssistantAnswer(reads, text);
    }

    /// <summary>Quarters of an hour for short work, halves from two hours on: what people write.</summary>
    internal static decimal Round(decimal hours) =>
        Math.Max(0.25m, hours < 2 ? Math.Round(hours * 4, MidpointRounding.AwayFromZero) / 4 : Math.Round(hours * 2, MidpointRounding.AwayFromZero) / 2);

    private static List<AiPoint> Points(JsonElement root, string name, IReadOnlyDictionary<string, string> sources) =>
        root.GetProperty(name).EnumerateArray()
            .Select(x => new AiPoint(Cut((x.GetProperty("text").GetString() ?? string.Empty).Trim(), MaxTextLength), sources.GetValueOrDefault((x.GetProperty("source").GetString() ?? string.Empty).Trim().Trim('[', ']').ToUpperInvariant())))
            .Where(x => x.Text.Length > 0)
            .Take(MaxItems)
            .ToList();

    private static List<string> Strings(JsonElement root, string name) =>
        root.GetProperty(name).EnumerateArray().Select(x => Cut((x.GetString() ?? string.Empty).Trim(), MaxTextLength)).Where(x => x.Length > 0).Take(MaxItems).ToList();

    private static string Need(JsonElement root, string name)
    {
        var value = root.GetProperty(name).GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? throw new AiException(AiErrorKind.BadReply) : value;
    }

    // Some compatible servers ignore the schema's form and wrap the JSON in a Markdown block.
    private static string Unwrap(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        return start >= 0 && end > start ? trimmed[start..(end + 1)] : trimmed;
    }

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length].TrimEnd() + "…";

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();
}
