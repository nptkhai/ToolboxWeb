using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>
/// List prices in USD per million tokens, to estimate what was used. Read on 2026-12-24 from
/// Anthropic's price list; other services are left out (their cost shows as unknown) rather than
/// guessed. A company contract or a discount is not known here: the provider's bill is what counts.
/// </summary>
public static class AiPricing
{
    private static readonly (string Model, decimal Input, decimal Output)[] Prices =
    [
        ("claude-fable-5-2", 8m, 40m),
        ("claude-opus-5-6", 4m, 20m),
        ("claude-opus-5-5", 4m, 20m),
        ("claude-sonnet-5-6", 2m, 10m),
        ("claude-sonnet-5-5", 2m, 10m),
        ("claude-haiku-5-5", 0.10m, 0.50m),
        ("claude-haiku-4-5", 1m, 5m)
    ];

    /// <summary>Null when the model's price is not in the list, or an agent CLI used the person's plan there.</summary>
    public static decimal? Estimate(string? kind, string model, long inputTokens, long outputTokens)
    {
        if (AiConnectionKinds.IsCli(kind))
        {
            return null;
        }

        foreach (var (name, input, output) in Prices)
        {
            // The service may answer with a dated name: "claude-haiku-4-5-20251001".
            if (model == name || model.StartsWith(name + "-", StringComparison.Ordinal))
            {
                return (inputTokens * input + outputTokens * output) / 1_000_000m;
            }
        }

        return null;
    }
}
