using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("41250.00", "41250.00")]
    [InlineData("-195.00", "-195.00")]
    [InlineData("0.00", "0.00")]
    [InlineData("1234567890123456.99", "1234567890123456.99")]
    public void Parse_and_ToApiString_round_trip_valid_api_money_strings(string wire, string expectedDecimal)
    {
        var expected = decimal.Parse(expectedDecimal, System.Globalization.CultureInfo.InvariantCulture);
        var parsed = Money.Parse(wire);

        parsed.Amount.ShouldBe(expected);
        parsed.ToApiString().ShouldBe(wire);
        parsed.ToString().ShouldBe(wire);
    }

    [Fact]
    public void Negative_zero_normalizes_to_positive_zero()
    {
        var parsed = Money.Parse("-0.00");
        parsed.ShouldBe(Money.Zero);
        parsed.IsZero.ShouldBeTrue();
        parsed.ToApiString().ShouldBe("0.00");

        var negZero = -Money.Zero;
        negZero.ToApiString().ShouldBe("0.00");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("100")]
    [InlineData("100.5")]
    [InlineData("100.123")]
    [InlineData("41,250.00")]
    [InlineData("₹41250.00")]
    [InlineData(" 100.00")]
    [InlineData("100.00 ")]
    [InlineData("+100.00")]
    [InlineData(".50")]
    [InlineData("12345678901234567.00")]
    [InlineData("1e2.00")]
    public void TryParse_and_Parse_reject_non_api_money_strings(string input)
    {
        Money.TryParse(input, out _).ShouldBeFalse();
        Should.Throw<FormatException>(() => Money.Parse(input));
    }

    [Fact]
    public void FromDecimal_rejects_more_than_two_decimal_places_and_overflow()
    {
        Should.Throw<ArgumentException>(() => Money.FromDecimal(10.125m));
        Should.Throw<ArgumentOutOfRangeException>(() => Money.FromDecimal(10_000_000_000_000_000.00m));
        Should.Throw<ArgumentOutOfRangeException>(() => Money.FromDecimal(-10_000_000_000_000_000.00m));
    }

    [Fact]
    public void Arithmetic_and_comparisons_preserve_two_decimal_precision()
    {
        var a = Money.Parse("100.25");
        var b = Money.Parse("40.75");

        (a + b).ToApiString().ShouldBe("141.00");
        (a - b).ToApiString().ShouldBe("59.50");
        (-b).ToApiString().ShouldBe("-40.75");
        (-b).Abs().ToApiString().ShouldBe("40.75");
        (a > b).ShouldBeTrue();
        Money.Sum([a, -b, Money.Parse("-59.50")]).ShouldBe(Money.Zero);
    }
}
