using TrueTally.Core;

namespace TrueTally.Importers;

public sealed record IndmoneyLrsRow(
    int RowNumber,
    DateOnly TransactionDate,
    string? BankUsed,
    string MoneyMovement,
    decimal InrAmount,
    decimal GstCharged,
    decimal TcsCharged,
    decimal BankFixedFee,
    decimal ExchangeRate,
    decimal UsdAmount,
    string? Broker)
{
    public bool IsDeposit => string.Equals(MoneyMovement, "Deposit", StringComparison.OrdinalIgnoreCase);

    public decimal TotalFeeInr => decimal.Round(GstCharged + BankFixedFee, 2, MidpointRounding.AwayFromZero);

    public decimal TotalOutflowInr => decimal.Round(InrAmount + TotalFeeInr, 2, MidpointRounding.AwayFromZero);
}

public sealed record IndmoneyLrsStatement(
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal TotalInr,
    decimal TotalGstInr,
    decimal TotalUsd,
    IReadOnlyList<IndmoneyLrsRow> Rows);

public sealed record IndmoneyWalletRow(
    int RowNumber,
    DateOnly Date,
    string Type,
    string Description,
    string MoneyMovement,
    decimal AmountUsd,
    string? Ticker,
    decimal Quantity,
    decimal PriceUsd,
    decimal CommissionUsd,
    decimal UpdatedTradeBalanceUsd,
    decimal UpdatedWithdrawableBalanceUsd)
{
    public bool IsMoneyIn => string.Equals(MoneyMovement, "Money In", StringComparison.OrdinalIgnoreCase);

    public bool IsSettlementDuplicate =>
        string.Equals(Type, "DEPOSIT SETTLEMENT", StringComparison.OrdinalIgnoreCase);

    public bool IsDepositOrWithdrawal =>
        string.Equals(Type, "DEPOSIT", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Type, "WITHDRAWAL", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Type, "WITHDRAW", StringComparison.OrdinalIgnoreCase);

    public bool IsTrade =>
        string.Equals(Type, "BUY", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Type, "SELL", StringComparison.OrdinalIgnoreCase);
}

public sealed record IndmoneyWalletStatement(
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal TotalMoneyInUsd,
    decimal TotalMoneyOutUsd,
    IReadOnlyList<IndmoneyWalletRow> Rows);

public sealed record IndmoneyHoldingRow(
    int RowNumber,
    string Symbol,
    string Name,
    decimal Quantity,
    decimal CostPriceUsd,
    decimal InvestedUsd,
    decimal MarketPriceUsd,
    decimal MarketValueUsd,
    decimal UnrealizedReturnsUsd,
    string? Broker);

public sealed record IndmoneyHoldingsStatement(
    DateOnly AsOfDate,
    string? AccountNumber,
    IReadOnlyList<IndmoneyHoldingRow> Rows);

public sealed record RebuiltWalletHolding(
    string Symbol,
    decimal Units,
    decimal InvestedUsd);

public sealed record IndmoneyHoldingsCheckResult(
    bool Passed,
    string? FailedCheck,
    string? FailedDetail);
