using System.Globalization;
using System.Text.RegularExpressions;

namespace TrueTally.Core;

/// <summary>
/// Two-decimal monetary value matching decimal(18,2) and the API decimal string contract.
/// </summary>
public readonly partial record struct Money : IComparable<Money>
{
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public static readonly Money Zero = new(0.00m);

    public decimal Amount { get; }

    public bool IsZero => Amount == 0m;
    public bool IsPositive => Amount > 0m;
    public bool IsNegative => Amount < 0m;

    private Money(decimal normalizedAmount)
    {
        Amount = normalizedAmount;
    }

    public static Money FromDecimal(decimal amount)
    {
        if (decimal.Round(amount, 2) != amount)
        {
            throw new ArgumentException("Money cannot have more than two decimal places.", nameof(amount));
        }

        if (amount < -MaxAmount || amount > MaxAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Money exceeds decimal(18,2) bounds.");
        }

        var normalized = amount == 0m
            ? 0.00m
            : decimal.Parse(amount.ToString("0.00", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        return new Money(normalized);
    }

    public static Money Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!TryParse(value, out var result))
        {
            throw new FormatException("Invalid API money string; expected '^-?\\d{1,16}\\.\\d{2}$'.");
        }

        return result;
    }

    public static bool TryParse(string? value, out Money result)
    {
        if (value is null || !ApiMoneyRegex().IsMatch(value))
        {
            result = default;
            return false;
        }

        if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            result = default;
            return false;
        }

        result = FromDecimal(parsed);
        return true;
    }

    public Money Abs() => Amount < 0m ? new Money(-Amount) : this;

    public string ToApiString() => Amount.ToString("0.00", CultureInfo.InvariantCulture);

    public override string ToString() => ToApiString();

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);

    public static Money operator +(Money left, Money right) => FromDecimal(left.Amount + right.Amount);
    public static Money operator -(Money left, Money right) => FromDecimal(left.Amount - right.Amount);
    public static Money operator -(Money value) => value.IsZero ? Zero : new Money(-value.Amount);

    public static bool operator <(Money left, Money right) => left.Amount < right.Amount;
    public static bool operator <=(Money left, Money right) => left.Amount <= right.Amount;
    public static bool operator >(Money left, Money right) => left.Amount > right.Amount;
    public static bool operator >=(Money left, Money right) => left.Amount >= right.Amount;

    public static Money Sum(IEnumerable<Money> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var total = 0.00m;
        foreach (var value in values)
        {
            total += value.Amount;
        }

        return FromDecimal(total);
    }

    [GeneratedRegex(@"^-?\d{1,16}\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex ApiMoneyRegex();
}
