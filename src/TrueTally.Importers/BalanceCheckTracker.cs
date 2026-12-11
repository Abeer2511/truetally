using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Validates running-balance and closing-balance arithmetic, accepting tiny bank sub-paisa
/// rounding jumps up to ₹0.05 total per section and continuing from the printed balance so
/// subsequent rows remain strictly validated.
/// </summary>
internal sealed class BalanceCheckTracker(bool isLiability)
{
    public const decimal MaxStepTolerance = 0.05m;
    public const decimal MaxSectionTotalTolerance = 0.05m;

    private readonly List<StatementRoundingAdjustment> _adjustments = [];
    private decimal _cumulativeAbsDiff;

    public IReadOnlyList<StatementRoundingAdjustment> Adjustments => _adjustments;

    public Money ValidateAndAdvance(
        string check,
        string location,
        DateOnly postingDate,
        int? lineIndex,
        Money expectedBalance,
        Money foundBalance)
    {
        if (foundBalance == expectedBalance)
        {
            return expectedBalance;
        }

        var printedDiff = foundBalance.Amount - expectedBalance.Amount;
        var absDiff = Math.Abs(printedDiff);
        if (absDiff > MaxStepTolerance || _cumulativeAbsDiff + absDiff > MaxSectionTotalTolerance)
        {
            throw new StatementParseException(
                "balance_check_failed",
                check: check,
                location: location,
                expected: expectedBalance.ToApiString(),
                found: foundBalance.ToApiString());
        }

        _cumulativeAbsDiff += absDiff;
        var accountDelta = isLiability ? -printedDiff : printedDiff;
        _adjustments.Add(new StatementRoundingAdjustment(
            Check: check,
            Location: location,
            PostingDate: postingDate,
            LineIndex: lineIndex,
            ExpectedBalance: expectedBalance,
            FoundBalance: foundBalance,
            AccountDelta: Money.FromDecimal(accountDelta)));

        return foundBalance;
    }
}
