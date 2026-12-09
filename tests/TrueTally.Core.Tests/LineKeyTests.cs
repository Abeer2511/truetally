using System.Security.Cryptography;
using System.Text;
using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class LineKeyTests
{
    [Fact]
    public void CanonicalString_matches_schema_definition_and_normalizes_reference()
    {
        var date = new DateOnly(2026, 11, 14);
        var amount = Money.Parse("1250.50");

        var canonical = LineKey.CanonicalString(3, date, amount, LineDirections.Debit, "  abC123456  ", 1);
        canonical.ShouldBe("3|2026-11-14|1250.50|D|ABC123456|1");

        var canonicalNoRef = LineKey.CanonicalString(3, date, amount, LineDirections.Credit, null, 2);
        canonicalNoRef.ShouldBe("3|2026-11-14|1250.50|C||2");

        var canonicalBlankRef = LineKey.CanonicalString(3, date, amount, LineDirections.Credit, "   ", 2);
        canonicalBlankRef.ShouldBe(canonicalNoRef);
    }

    [Fact]
    public void Compute_returns_lowercase_sha256_of_canonical_utf8_string()
    {
        var date = new DateOnly(2026, 11, 14);
        var amount = Money.Parse("450.00");

        var canonical = LineKey.CanonicalString(1, date, amount, LineDirections.Debit, "rrn9988", 1);
        var expectedHex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

        var actual = LineKey.Compute(1, date, amount, LineDirections.Debit, "RRN9988", 1);

        actual.ShouldBe(expectedHex);
        actual.Length.ShouldBe(64);
        actual.ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Occurrence_distinguishes_repeated_identical_rows_on_same_day()
    {
        var date = new DateOnly(2026, 11, 20);
        var amount = Money.Parse("2500.00");

        var firstCanonical = LineKey.CanonicalString(2, date, amount, LineDirections.Debit, "ACH123", 1);
        var secondCanonical = LineKey.CanonicalString(2, date, amount, LineDirections.Debit, "ACH123", 2);

        firstCanonical.ShouldNotBe(secondCanonical);

        var firstHash = LineKey.Compute(2, date, amount, LineDirections.Debit, "ACH123", 1);
        var secondHash = LineKey.Compute(2, date, amount, LineDirections.Debit, "ACH123", 2);

        firstHash.ShouldNotBe(secondHash);
    }

    [Fact]
    public void LineKey_rejects_invalid_arguments()
    {
        var date = new DateOnly(2026, 11, 20);
        var validAmount = Money.Parse("10.00");

        Should.Throw<ArgumentOutOfRangeException>(() => LineKey.Compute(0, date, validAmount, LineDirections.Debit, null, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => LineKey.Compute(1, date, Money.Zero, LineDirections.Debit, null, 1));
        Should.Throw<ArgumentException>(() => LineKey.Compute(1, date, validAmount, "X", null, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => LineKey.Compute(1, date, validAmount, LineDirections.Debit, null, 0));
    }
}
