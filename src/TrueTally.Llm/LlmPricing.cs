namespace TrueTally.Llm;

internal static class LlmPricing
{
    public readonly record struct ModelRate(decimal InputPerMillionUsd, decimal OutputPerMillionUsd);

    private static readonly ModelRate DefaultRate = new(0.40m, 1.60m);

    public static decimal ComputeCostUsd(string? model, int inputTokens, int outputTokens)
    {
        var rate = ResolveRate(model);
        var inCost = Math.Max(0, inputTokens) / 1_000_000m * rate.InputPerMillionUsd;
        var outCost = Math.Max(0, outputTokens) / 1_000_000m * rate.OutputPerMillionUsd;
        return decimal.Round(inCost + outCost, 6, MidpointRounding.AwayFromZero);
    }

    private static ModelRate ResolveRate(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return DefaultRate;
        }

        var normalized = model.Trim().ToLowerInvariant();
        if (normalized.Contains("nano", StringComparison.Ordinal))
        {
            return new(0.10m, 0.40m);
        }

        if (normalized.Contains("mini", StringComparison.Ordinal) || normalized.Contains("luna", StringComparison.Ordinal))
        {
            return new(0.40m, 1.60m);
        }

        if (normalized.StartsWith("gpt-5", StringComparison.Ordinal) || normalized.StartsWith("gpt-4.1", StringComparison.Ordinal))
        {
            return new(2.00m, 8.00m);
        }

        return DefaultRate;
    }
}
