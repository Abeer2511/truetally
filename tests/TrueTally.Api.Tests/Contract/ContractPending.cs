namespace TrueTally.Api.Tests.Contract;

/// <summary>
/// Operations in <c>docs/api/openapi.yaml</c> not yet implemented. This list must only shrink.
/// </summary>
public static class ContractPending
{
    public static readonly IReadOnlySet<string> PendingOperationIds = new HashSet<string>(StringComparer.Ordinal)
    {
        // Stage 2+: unknown payees, manual entries, counterparties, transfers, months, analytics
        "listUnknownPayees",
        "createManualEntry",
        "listCounterparties",
        "createCounterparty",
        "updateCounterparty",
        "listCounterpartyRules",
        "createCounterpartyRule",
        "previewCounterpartyRule",
        "updateCounterpartyRule",
        "retireCounterpartyRule",
        "listTransfers",
        "createTransferLink",
        "confirmTransfer",
        "rejectTransfer",
        "getCoverage",
        "listMonths",
        "getCloseChecklist",
        "closeMonth",
        "addCoverageExemption",
        "listImportSessions",
        "startImportSession",
        "endImportSession",
    };
}
