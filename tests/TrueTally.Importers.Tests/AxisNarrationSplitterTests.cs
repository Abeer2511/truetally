using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Importers.Tests;

public sealed class AxisNarrationSplitterTests
{
    [Theory]
    [MemberData(nameof(NarrationCases))]
    public void Split_extracts_expected_fields_without_crashing(
        string? narration,
        string? chqNumber,
        string expectedChannel,
        string? expectedUpiKind,
        string? expectedRef,
        string? expectedName,
        string? expectedVpa,
        string? expectedBank)
    {
        var result = AxisNarrationSplitter.Split(narration, chqNumber);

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
            "UPI/P2M/821373101413/MORINLU WAVE WAVERJA /Pero d/VALENB BANK",
            null,
            Channels.Upi,
            UpiKinds.P2M,
            "821373101413",
            "MORINLU WAVE WAVERJA",
            null,
            "VALENB BANK",
        ];

        yield return
        [
            "UPI/P2A/579529186153/SOVALS MORINZ /Pero d/AXIS BANK",
            null,
            Channels.Upi,
            UpiKinds.P2A,
            "579529186153",
            "SOVALS MORINZ",
            null,
            "AXIS BANK",
        ];

        yield return
        [
            "UPI/P2A/410545673653/DOVANM LU/UTIB/UPI/",
            null,
            Channels.Upi,
            UpiKinds.P2A,
            "410545673653",
            "DOVANM LU",
            null,
            "UTIB",
        ];

        yield return
        [
            "UPI/P2M/426107127390/Morinl Ka/AXIS BANK/novalnin//R4Z/",
            null,
            Channels.Upi,
            UpiKinds.P2M,
            "426107127390",
            "Morinl Ka",
            null,
            "AXIS BANK",
        ];

        yield return
        [
            "UPI/P2A/112233445566/ARJUN PATEL/arjun@okaxis/AXIS BANK",
            null,
            Channels.Upi,
            UpiKinds.P2A,
            "112233445566",
            "ARJUN PATEL",
            "arjun@okaxis",
            "AXIS BANK",
        ];

        yield return
        [
            "NEFT/AMVXD79930351625/SORINVALENSOVA G ELMORNE MOR/QUOR BANK/QUORI SOR 982997420",
            null,
            Channels.Neft,
            null,
            "AMVXD79930351625",
            "SORINVALENSOVA G ELMORNE MOR",
            null,
            "QUOR BANK",
        ];

        yield return
        [
            "RD/079688357474825/VERIN VAL TAL",
            null,
            Channels.Rd,
            null,
            "079688357474825",
            "VERIN VAL TAL",
            null,
            null,
        ];

        yield return
        [
            "NIN-RD/135698294067753/RALEN QUE ULV",
            null,
            Channels.Rd,
            null,
            "135698294067753",
            "RALEN QUE ULV",
            null,
            null,
        ];

        yield return
        [
            "ATM-MEER- AXIS/GVWS08002/0125/783377/HALONOR",
            null,
            Channels.Atm,
            null,
            "783377",
            null,
            null,
            null,
        ];

        yield return
        [
            "ATM-RALE/PERONDOV KAVIRKEST/CADELRA/675138",
            null,
            Channels.Atm,
            null,
            "675138",
            null,
            null,
            null,
        ];

        yield return
        [
            "IN:062885624203185:Int.Pd:01-07-2026 to 30-09-2026",
            null,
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
            null,
            Channels.Charge,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            "CLG/XYZ SERVICES",
            "445566",
            Channels.Cheque,
            null,
            "445566",
            null,
            null,
            null,
        ];

        yield return
        [
            "CR TO For 249634217583706",
            null,
            Channels.Other,
            null,
            null,
            null,
            null,
            null,
        ];

        yield return
        [
            null,
            null,
            Channels.Other,
            null,
            null,
            null,
            null,
            null,
        ];
    }
}
