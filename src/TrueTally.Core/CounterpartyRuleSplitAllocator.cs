namespace TrueTally.Core;

/// <summary>
/// Allocates a statement line amount across percentage splits using exact integer arithmetic
/// (largest-remainder method) so allocated amounts always sum exactly to the line amount.
/// </summary>
public static class CounterpartyRuleSplitAllocator
{
    public const decimal ExpectedPercentTotal = 100.00m;

    public static IReadOnlyList<Money> AllocateByPercent(
        Money totalAmount,
        IReadOnlyList<decimal> percents)
    {
        ArgumentNullException.ThrowIfNull(percents);
        if (percents.Count == 0)
        {
            throw new ArgumentException("At least one split percentage is required.", nameof(percents));
        }

        if (totalAmount.Amount <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(totalAmount), "Total amount must be positive.");
        }

        // Convert to basis points * 100 (integer hundredths of a percent: 100.00% = 10,000).
        var weights = new long[percents.Count];
        long totalWeight = 0;
        for (var i = 0; i < percents.Count; i++)
        {
            var rounded = decimal.Round(percents[i], 2, MidpointRounding.AwayFromZero);
            if (rounded <= 0m || rounded > ExpectedPercentTotal)
            {
                throw new ArgumentOutOfRangeException(nameof(percents), "Each split percentage must be between 0.01 and 100.00.");
            }

            var bp = (long)(rounded * 100m);
            weights[i] = bp;
            totalWeight += bp;
        }

        if (totalWeight != 10_000L)
        {
            throw new ArgumentException("Split percentages must sum to 100.00%.", nameof(percents));
        }

        // Work in exact paise (1 rupee = 100 paise) using Int128 to avoid overflow.
        var totalPaise = (long)decimal.Round(totalAmount.Amount * 100m, 0, MidpointRounding.AwayFromZero);
        var allocated = new long[weights.Length];
        var remainders = new (Int128 Remainder, int Index)[weights.Length];
        long assigned = 0;

        for (var i = 0; i < weights.Length; i++)
        {
            var numerator = (Int128)totalPaise * weights[i];
            var floor = (long)(numerator / totalWeight);
            var rem = numerator % totalWeight;
            allocated[i] = floor;
            remainders[i] = (rem, i);
            assigned += floor;
        }

        var leftover = totalPaise - assigned;
        if (leftover > 0)
        {
            Array.Sort(remainders, static (a, b) =>
            {
                var cmp = b.Remainder.CompareTo(a.Remainder);
                return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
            });

            for (var i = 0; i < leftover; i++)
            {
                allocated[remainders[i].Index] += 1;
            }
        }

        var result = new Money[allocated.Length];
        for (var i = 0; i < allocated.Length; i++)
        {
            result[i] = Money.FromDecimal(allocated[i] / 100m);
        }

        return result;
    }
}
