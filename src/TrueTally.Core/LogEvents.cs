using System.Reflection;

namespace TrueTally.Core;

/// <summary>
/// Single catalogue of structured event codes used across TrueTally logs (D-063).
/// </summary>
public static class LogEvents
{
    public const string HostStarted = "host.started";
    public const string HostStopped = "host.stopped";
    public const string HostTaskStarted = "host.task_started";
    public const string HostTaskCompleted = "host.task_completed";
    public const string HostTaskFailed = "host.task_failed";
    public const string HostSchemaBehind = "host.schema_behind";

    public const string HttpHostRejected = "http.host_rejected";
    public const string HttpUnhandledError = "http.unhandled_error";

    public const string AuthUnlocked = "auth.unlocked";
    public const string AuthUnlockFailed = "auth.unlock_failed";
    public const string AuthLockedOut = "auth.locked_out";
    public const string AuthLocked = "auth.locked";

    public const string JobStarted = "job.started";
    public const string JobCompleted = "job.completed";
    public const string JobFailed = "job.failed";
    public const string JobStaleReset = "job.stale_reset";

    public const string BackupStarted = "backup.started";
    public const string BackupCompleted = "backup.completed";
    public const string BackupFailed = "backup.failed";
    public const string BackupCopiedMirror = "backup.copied_mirror";
    public const string BackupExternalConfirmed = "backup.external_confirmed";
    public const string BackupRestoreVerified = "backup.restore_verified";

    public const string AccountCreated = "account.created";
    public const string AccountUpdated = "account.updated";
    public const string AccountOpeningAdjusted = "account.opening_adjusted";
    public const string AccountArchived = "account.archived";
    public const string AccountUnarchived = "account.unarchived";
    public const string AccountDeleted = "account.deleted";
    public const string CategoryUpdated = "category.updated";
    public const string SettingsUpdated = "settings.updated";

    public const string DocumentUploaded = "document.uploaded";
    public const string DocumentDuplicateSkipped = "document.duplicate_skipped";
    public const string DocumentParsed = "document.parsed";
    public const string DocumentRejected = "document.rejected";
    public const string DocumentCommitted = "document.committed";
    public const string DocumentUndone = "document.undone";
    public const string DocumentRetried = "document.retried";
    public const string ImportsReset = "imports.reset";

    public const string DeriverEntryReplaced = "deriver.entry_replaced";
    public const string LabelUpdated = "label.updated";
    public const string MonthClosed = "month.closed";
    public const string MonthReopened = "month.reopened";
    public const string CoverageExempted = "coverage.exempted";

    public const string CounterpartyCreated = "counterparty.created";
    public const string CounterpartyUpdated = "counterparty.updated";
    public const string RuleCreated = "rule.created";
    public const string RuleUpdated = "rule.updated";
    public const string RuleRetired = "rule.retired";

    public const string TransferMatched = "transfer.matched";
    public const string TransferCreated = "transfer.created";
    public const string TransferConfirmed = "transfer.confirmed";
    public const string TransferRejected = "transfer.rejected";

    public const string ImportSessionStarted = "session.started";
    public const string ImportSessionEnded = "session.ended";
    public const string EntryManualCreated = "entry.manual_created";

    public const string LlmCallCompleted = "llm.call_completed";
    public const string LlmCallRefusedSize = "llm.call_refused_size";
    public const string LlmCallFailed = "llm.call_failed";
    public const string ExtractionReviewCreated = "review.extraction_created";
    public const string ExtractionReviewFixed = "review.extraction_fixed";
    public const string ExtractionReviewDiscarded = "review.extraction_discarded";
    public const string FixedDepositChanged = "portfolio.fixed_deposit_changed";
    public const string InsurancePolicyChanged = "portfolio.insurance_policy_changed";
    public const string LoanChanged = "portfolio.loan_changed";
    public const string ValuationRecorded = "portfolio.valuation_recorded";
    public const string SipCreated = "portfolio.sip_created";
    public const string SipUpdated = "portfolio.sip_updated";
    public const string SipDeleted = "portfolio.sip_deleted";
    public const string StockWalletUpdated = "portfolio.stock_wallet_updated";
    public const string CostAllocationChanged = "portfolio.cost_allocation_changed";
    public const string InstrumentTagsUpdated = "portfolio.instrument_tags_updated";

    public static IReadOnlyList<string> All { get; } = typeof(LogEvents)
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(static f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
        .Select(static f => (string)f.GetRawConstantValue()!)
        .ToArray();
}
