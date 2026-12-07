namespace TrueTally.Api.Tests.Contract;

/// <summary>
/// Operations in <c>docs/api/openapi.yaml</c> not yet implemented. This list must only shrink.
/// </summary>
public static class ContractPending
{
    public static readonly IReadOnlySet<string> PendingOperationIds = new HashSet<string>(StringComparer.Ordinal)
    {
        // S1-14: health & diagnostics
        "getHealth",
        "getDiagnosticBundle",

        // S1-13: backups
        "listBackups",
        "startBackup",

        // S1-10: accounts, categories, settings
        "listAccounts",
        "createAccount",
        "getAccount",
        "updateAccount",
        "listCategories",
        "createCategory",
        "updateCategory",
        "getSettings",
        "updateSettings",

        // S1-11: jobs
        "listJobs",
        "getJob",
        "retryJob",

        // Stage 2+: documents, document passwords, lines, labels, entries, counterparties, transfers, months, analytics
        "listDocuments",
        "uploadDocuments",
        "getDocument",
        "getImportPreview",
        "commitImport",
        "undoImport",
        "listDocumentPasswords",
        "setDocumentPassword",
        "deleteDocumentPassword",
        "listLines",
        "setLabel",
        "clearLabel",
        "bulkLabel",
        "listUnknownPayees",
        "listEntries",
        "createManualEntry",
        "getEntry",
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
        "getMonthlySpending",
        "getSpendingTrend",
    };
}
