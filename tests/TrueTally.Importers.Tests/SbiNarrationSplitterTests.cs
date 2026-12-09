using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Importers.Tests;

public sealed class SbiNarrationSplitterTests
{
    [Theory]
    [MemberData(nameof(NarrationCases))]
    public void Split_extracts_expected_fields_without_crashing(
        string? narration,
        string? tableRef,
        string expectedChannel,
        string? expectedUpiKind,
        string? expectedRef,
        string? expectedName,
        string? expectedVpa,
        string? expectedBank)
    {
        var result = SbiNarrationSplitter.Split(narration, tableRef);

        result.Channel.ShouldBe(expectedChannel);
        result.UpiKind.ShouldBe(expectedUpiKind);
        result.Reference.ShouldBe(expectedRef);
        result.CounterpartyName.ShouldBe(expectedName);
        result.CounterpartyVpa.ShouldBe(expectedVpa);
        result.CounterpartyBank.ShouldBe(expectedBank);
    }

    public static IEnumerable<object?[]> NarrationCases()
    {
        yield return
        [
            "UPI/CR/689857693934/PAVELHA /HDFC/fki3569@ok/Elmor",
            "-",
            Channels.Upi,
            UpiKinds.Cr,
            "689857693934",
            "PAVELHA",
            "fki3569@ok",
            "HDFC",
        ];

        yield return
        [
            "UPI/DR/306416589612/PERON XE/UTIB/0246zvbry@/UPI",
            "-",
            Channels.Upi,
            UpiKinds.Dr,
            "306416589612",
            "PERON XE",
            "0246zvbry@",
            "UTIB",
        ];

        yield return
        [
            "UPI/DR/248868002800/QUORI F/SBIN/9937523479/Nind",
            null,
            Channels.Upi,
            UpiKinds.Dr,
            "248868002800",
            "QUORI F",
            "9937523479",
            "SBIN",
        ];

        yield return
        [
            "IMPS/274249552052/vru-RB418-XSVTHIZR/334023345",
            "-",
            Channels.Imps,
            null,
            "274249552052",
            "vru-RB418-XSVTHIZR",
            null,
            null,
        ];

        yield return
        [
            "IMPS/672882751733/tmr-JH472-ZZPGLTME/IMPS",
            "-",
            Channels.Imps,
            null,
            "672882751733",
            "tmr-JH472-ZZPGLTME",
            null,
            null,
        ];

        yield return
        [
            "ACHDr RNWG54191849944939 TARINA SOVALDOV RALE",
            "-",
            Channels.Ach,
            null,
            "RNWG54191849944939",
            "TARINA SOVALDOV RALE",
            null,
            null,
        ];

        yield return
        [
            "ACHCr KLXO47977324402010 DOVAN ELMORXER",
            "-",
            Channels.Ach,
            null,
            "KLXO47977324402010",
            "DOVAN ELMORXER",
            null,
            null,
        ];

        yield return
        [
            "NEFT*HDFC0000123*HDFCN5202611123456*ACME CONSULTING",
            "-",
            Channels.Neft,
            null,
            "HDFCN5202611123456",
            "ACME CONSULTING",
            null,
            null,
        ];

        yield return
        [
            "RTGS/SBINR5202611998877/ALPHACORP",
            null,
            Channels.Rtgs,
            null,
            "SBINR5202611998877",
            "ALPHACORP",
            null,
            null,
        ];

        yield return
        [
            "ATM WDL 409912 KOLKATA MAIN",
            "-",
            Channels.Atm,
            null,
            "409912",
            null,
            null,
            null,
        ];

        yield return
        [
            "INTEREST CREDIT",
            "-",
            Channels.Interest,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            "INTEREST",
            "-",
            Channels.Interest,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            "SMS ALERT CHARGES Q3",
            "CHG001",
            Channels.Charge,
            null,
            "CHG001",
            null,
            null,
            null,
        ];

        yield return
        [
            "DIRECT DR",
            "-",
            Channels.Other,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            "E.N. DEPOSIT TRANSFER",
            "-",
            Channels.Other,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            "TOTALLY UNKNOWN NARRATION SHAPE / WITHOUT SLASHES OR NUMBERS",
            "CHQ12345",
            Channels.Other,
            null,
            "CHQ12345",
            null,
            null,
            null,
        ];

        yield return
        [
            "UPI/CR",
            null,
            Channels.Upi,
            UpiKinds.Cr,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            null,
            "-",
            Channels.Other,
            null,
            null,
            null,
            null,
            null,
        ];
    }
}
