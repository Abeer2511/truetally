using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class CounterpartyRuleSplitAllocatorTests
{
    [Fact]
    public void Allocates_exact_hundred_percent_splits_with_largest_remainder_rounding()
    {
        var icloud = CounterpartyRuleSplitAllocator.AllocateByPercent(
            Money.Parse("500.00"),
            [20m, 20m, 20m, 20m, 20m]);
        icloud.Select(static m => m.ToApiString()).ShouldBe(["100.00", "100.00", "100.00", "100.00", "100.00"]);

        var uneven = CounterpartyRuleSplitAllocator.AllocateByPercent(
            Money.Parse("100.00"),
            [33.34m, 33.33m, 33.33m]);
        uneven.Select(static m => m.ToApiString()).ShouldBe(["33.34", "33.33", "33.33"]);
        Money.Sum(uneven).ShouldBe(Money.Parse("100.00"));

        var oddBill = CounterpartyRuleSplitAllocator.AllocateByPercent(
            Money.Parse("333.33"),
            [20m, 40m, 40m]);
        Money.Sum(oddBill).ShouldBe(Money.Parse("333.33"));
    }

    [Fact]
    public void Rejects_percentages_not_summing_to_hundred()
    {
        Should.Throw<ArgumentException>(() =>
            CounterpartyRuleSplitAllocator.AllocateByPercent(Money.Parse("500.00"), [50m, 40m]));
    }
}
