using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class CounterpartyRuleMatcherTests
{
    private static MatchableStatementLine Line(
        long id = 1,
        int accountId = 4,
        string date = "2026-11-10",
        string dir = LineDirections.Debit,
        string desc = "UPI/DR/123456789012/SWIGGY/ICIC/swiggy@icici/Food",
        string channel = Channels.Upi,
        string? reference = "123456789012",
        string? name = "SWIGGY",
        string? vpa = "swiggy@icici",
        decimal amount = 499.00m) =>
        new(id, accountId, DateOnly.Parse(date), dir, desc, channel, reference, name, vpa, Money.FromDecimal(amount));

    [Fact]
    public void Matches_all_rule_fields_case_insensitively_with_normalized_whitespace()
    {
        var line = Line(
            desc: "NEFT*HDFC0001*ACME   PVT   LTD",
            channel: Channels.Neft,
            reference: "NEFTREF99",
            name: "ACME   PVT   LTD",
            vpa: "acme.pay@okaxis");

        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "ACME.PAY@", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(2, 10, RuleMatchFields.VpaExact, "ACME.PAY@OKAXIS", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(3, 10, RuleMatchFields.NamePrefix, "acme pvt", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(4, 10, RuleMatchFields.NameContains, "pvt ltd", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(5, 10, RuleMatchFields.DescriptorContains, "acme pvt", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(6, 10, RuleMatchFields.ReferenceExact, "neftref99", null, null, 100, null, false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(7, 10, RuleMatchFields.Channel, "NEFT", null, null, 100, null, false, false)).ShouldBeTrue();
    }

    [Fact]
    public void Enforces_account_direction_effective_from_retired_and_archived_filters()
    {
        var line = Line(accountId: 4, date: "2026-11-10", dir: LineDirections.Debit);

        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", 5, null, 100, null, false, false)).ShouldBeFalse();
        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", 4, LineDirections.Credit, 100, null, false, false)).ShouldBeFalse();
        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", 4, LineDirections.Debit, 100, new DateOnly(2026, 11, 11), false, false)).ShouldBeFalse();
        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", 4, LineDirections.Debit, 100, new DateOnly(2026, 11, 10), false, false)).ShouldBeTrue();
        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", null, null, 100, null, true, false)).ShouldBeFalse();
        CounterpartyRuleMatcher.Matches(line, new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", null, null, 100, null, false, true)).ShouldBeFalse();
    }

    [Fact]
    public void FindWinningRule_prefers_lowest_priority_then_newest_id()
    {
        var line = Line();
        MatchableCounterpartyRule[] rules =
        [
            new(10, 1, RuleMatchFields.VpaPrefix, "swiggy@", null, null, 100, null, false, false),
            new(20, 2, RuleMatchFields.NameContains, "SWIGGY", null, null, 100, null, false, false),
            new(15, 3, RuleMatchFields.DescriptorContains, "SWIGGY", null, null, 50, null, false, false),
        ];

        // Priority 50 beats priority 100.
        CounterpartyRuleMatcher.FindWinningRule(line, rules)!.Id.ShouldBe(15);

        // On tie at priority 100, newest Id (20) beats older Id (10).
        CounterpartyRuleMatcher.FindWinningRule(line, rules.Take(2))!.Id.ShouldBe(20);
    }

    [Fact]
    public void Enforces_optional_exact_amount_criterion()
    {
        var line = Line(amount: 499.00m);

        CounterpartyRuleMatcher.Matches(
            line,
            new(1, 10, RuleMatchFields.VpaPrefix, "swiggy@", null, null, 100, null, false, false, Money.FromDecimal(499.00m)))
            .ShouldBeTrue();

        CounterpartyRuleMatcher.Matches(
            line,
            new(2, 10, RuleMatchFields.VpaPrefix, "swiggy@", null, null, 100, null, false, false, Money.FromDecimal(500.00m)))
            .ShouldBeFalse();
    }
}
