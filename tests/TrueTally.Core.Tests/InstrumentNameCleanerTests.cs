using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class InstrumentNameCleanerTests
{
    [Theory]
    [InlineData(
        "ACME FINANCE LIMITED#NEW EQUITY SHARES WITH FACE VALUE RE.1/- AFTER SUB",
        "Acme Finance Limited")]
    [InlineData(
        "EQUITY SHARES WITH FACE VALUE RE. 1/- AFTER NORTHERN BANK LIMITED#NEW",
        "Northern Bank Limited")]
    [InlineData(
        "SPECTRUM COATINGS LIMITED # NEW EQUITY SHARES OF RE.1/- AFTER SUB DIVISION",
        "Spectrum Coatings Limited")]
    [InlineData(
        "EQUITY SHARES OF RS. 10/- EACH APEX MOTORS LIMITED#NEW",
        "Apex Motors Limited")]
    [InlineData(
        "ZENITH STEEL LIMITED - EQUITY SHARES WITH FACE VALUE RS. 5/- EACH AFTER SPLIT",
        "Zenith Steel Limited")]
    [InlineData(
        "RBL BANK LIMITED#NEW EQUITY SHARES OF RE.1/- AFTER SUB",
        "RBL Bank Limited")]
    [InlineData(
        "KVB BANK LIMITED # NEW",
        "KVB Bank Limited")]
    [InlineData(
        "KPIT TECHNOLOGIES LIMITED",
        "KPIT Technologies Limited")]
    [InlineData(
        "L&T TECHNOLOGY SERVICES LIMITED",
        "L&T Technology Services Limited")]
    [InlineData(
        "DR. REDDY'S LABORATORIES LIMITED",
        "Dr. Reddy's Laboratories Limited")]
    [InlineData(
        "STATE BANK OF INDIA",
        "State Bank of India")]
    [InlineData(
        "NEW INDIA ASSURANCE COMPANY LIMITED#NEW EQUITY SHARES",
        "New India Assurance Company Limited")]
    public void Strips_corporate_action_noise_and_formats_all_caps_names(string raw, string expected)
    {
        InstrumentNameCleaner.CleanDisplayName(raw).ShouldBe(expected);
        // Calling CleanDisplayName on already-clean output is idempotent.
        InstrumentNameCleaner.CleanDisplayName(expected).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Axis ELSS Tax Saver Direct Growth", "Axis ELSS Tax Saver Direct Growth")]
    [InlineData("7.18% GOI 2033", "7.18% GOI 2033")]
    [InlineData("MSFT", "MSFT")]
    [InlineData("Equity Linked Savings Scheme", "Equity Linked Savings Scheme")]
    [InlineData("9.50% Sovereign Bond Series #2", "9.50% Sovereign Bond Series #2")]
    [InlineData("   ", "")]
    public void Preserves_mixed_case_short_tickers_and_meaningful_phrases(string raw, string expected)
    {
        InstrumentNameCleaner.CleanDisplayName(raw).ShouldBe(expected);
    }
}
