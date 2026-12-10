using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class UnknownPayeeGrouperTests
{
    [Fact]
    public void Groups_by_vpa_prefix_mandate_ref_truncated_name_and_sorts_largest_total_first()
    {
        UnknownPayeeLine[] lines =
        [
            // SBI truncated VPA + full VPA should collapse into one vpa_prefix group ("swiggy@").
            new(1, 4, new string('a', 64), new DateOnly(2026, 11, 1), Money.FromDecimal(400.00m), LineDirections.Debit,
                "UPI/DR/111/SWIGGY/ICIC/swiggy@ic/Lunch", Channels.Upi, UpiKinds.Dr, "111", "SWIGGY", "swiggy@ic"),
            new(2, 5, new string('b', 64), new DateOnly(2026, 11, 2), Money.FromDecimal(600.00m), LineDirections.Debit,
                "UPI/P2M/222/SWIGGY LIMITED/Lunch", Channels.Upi, UpiKinds.P2M, "222", "SWIGGY LIMITED", "swiggy@icici"),

            // Same ACH mandate printed with different name lengths must group together via reference_exact.
            new(3, 4, new string('c', 64), new DateOnly(2026, 11, 3), Money.FromDecimal(3500.00m), LineDirections.Debit,
                "ACHDr MANDATE99 ACME INSUR", Channels.Ach, null, "MANDATE99", "ACME INSUR", null),
            new(4, 4, new string('d', 64), new DateOnly(2026, 10, 3), Money.FromDecimal(3500.00m), LineDirections.Debit,
                "ACHDr MANDATE99 ACME INSURANCE INDIA", Channels.Ach, null, "MANDATE99", "ACME INSURANCE INDIA", null),

            // Truncated SBI name without VPA groups via name_prefix.
            new(5, 4, new string('e', 64), new DateOnly(2026, 11, 5), Money.FromDecimal(250.00m), LineDirections.Debit,
                "IMPS/999/METRO SUPERMARKET", Channels.Imps, null, "999", "METRO SUPERM", null),
            new(6, 5, new string('f', 64), new DateOnly(2026, 11, 6), Money.FromDecimal(300.00m), LineDirections.Debit,
                "IMPS/998/METRO SUPERMARKET LTD", Channels.Imps, null, "998", "METRO SUPERMARKET LTD", null),
        ];

        var groups = UnknownPayeeGrouper.Group(lines, [(42, "SWIGGY LIMITED")]);

        groups.Count.ShouldBe(3);

        // Largest total first: ACH mandate = 7000.00
        groups[0].MatchField.ShouldBe(RuleMatchFields.ReferenceExact);
        groups[0].Pattern.ShouldBe("MANDATE99");
        groups[0].DisplayGuess.ShouldBe("ACME INSURANCE INDIA");
        groups[0].LineCount.ShouldBe(2);
        groups[0].TotalOut.ShouldBe(Money.FromDecimal(7000.00m));

        // Second: VPA group = 1000.00
        groups[1].MatchField.ShouldBe(RuleMatchFields.VpaPrefix);
        groups[1].Pattern.ShouldBe("swiggy@");
        groups[1].LineCount.ShouldBe(2);
        groups[1].TotalOut.ShouldBe(Money.FromDecimal(1000.00m));
        groups[1].SuggestedCounterpartyId.ShouldBe(42);

        // Third: name prefix group = 550.00
        groups[2].MatchField.ShouldBe(RuleMatchFields.NamePrefix);
        groups[2].Pattern.ShouldBe("METRO SUPE");
        groups[2].DisplayGuess.ShouldBe("METRO SUPERMARKET LTD");
        groups[2].LineCount.ShouldBe(2);
        groups[2].TotalOut.ShouldBe(Money.FromDecimal(550.00m));
    }
}
