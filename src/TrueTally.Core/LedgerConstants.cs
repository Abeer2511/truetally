namespace TrueTally.Core;

public static class AccountKinds
{
    public const string Savings = "savings";
    public const string CreditCard = "credit_card";
    public const string Cash = "cash";
    public const string Epf = "epf";
    public const string Ppf = "ppf";
    public const string Fd = "fd";
    public const string Rd = "rd";
    public const string Investment = "investment";
    public const string UsBroker = "us_broker";
    public const string Loan = "loan";
    public const string MoneyLent = "money_lent";
    public const string Clearing = "clearing";

    public static readonly IReadOnlyList<string> All =
    [
        Savings, CreditCard, Cash, Epf, Ppf, Fd, Rd, Investment, UsBroker, Loan, MoneyLent, Clearing,
    ];

    /// <summary>
    /// Returns true for account kinds issued with a bank, card, deposit, or loan account number
    /// whose last 4 digits must be recorded when creating or editing the account.
    /// </summary>
    public static bool RequiresMaskedIdentifier(string kind) =>
        kind is Savings or CreditCard or Fd or Rd or Loan;
}

public static class Institutions
{
    public const string Sbi = "sbi";
    public const string Axis = "axis";
    public const string SbiCard = "sbi_card";
    public const string Icici = "icici";
    public const string Indmoney = "indmoney";
    public const string Cdsl = "cdsl";
    public const string Epfo = "epfo";
    public const string PpfBank = "ppf_bank";
    public const string Self = "self";

    public static readonly IReadOnlyList<string> All =
    [
        Sbi, Axis, SbiCard, Icici, Indmoney, Cdsl, Epfo, PpfBank, Self,
    ];
}

public static class CategoryKinds
{
    public const string Income = "income";
    public const string Expense = "expense";
    public const string Tax = "tax";
    public const string Equity = "equity";
    public const string Suspense = "suspense";

    public static readonly IReadOnlyList<string> All =
    [
        Income, Expense, Tax, Equity, Suspense,
    ];
}

public static class Buckets
{
    public const string Need = "need";
    public const string Want = "want";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All =
    [
        Need, Want, None,
    ];
}

public static class EntryKinds
{
    public const string Spend = "spend";
    public const string Income = "income";
    public const string Transfer = "transfer";
    public const string CardPayment = "card_payment";
    public const string Investment = "investment";
    public const string Refund = "refund";
    public const string OpeningBalance = "opening_balance";
    public const string Adjustment = "adjustment";
    public const string Unclassified = "unclassified";

    public static readonly IReadOnlyList<string> All =
    [
        Spend, Income, Transfer, CardPayment, Investment, Refund, OpeningBalance, Adjustment, Unclassified,
    ];
}

public static class EntryOrigins
{
    public const string Derived = "derived";
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All =
    [
        Derived, Manual,
    ];
}

public static class LineDirections
{
    public const string Debit = "D";
    public const string Credit = "C";

    public static readonly IReadOnlyList<string> All =
    [
        Debit, Credit,
    ];
}

public static class Channels
{
    public const string Upi = "upi";
    public const string Imps = "imps";
    public const string Neft = "neft";
    public const string Rtgs = "rtgs";
    public const string Ach = "ach";
    public const string Atm = "atm";
    public const string Card = "card";
    public const string Rd = "rd";
    public const string Cheque = "cheque";
    public const string Interest = "interest";
    public const string Charge = "charge";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        Upi, Imps, Neft, Rtgs, Ach, Atm, Card, Rd, Cheque, Interest, Charge, Other,
    ];
}

public static class UpiKinds
{
    public const string P2A = "P2A";
    public const string P2M = "P2M";
    public const string Cr = "CR";
    public const string Dr = "DR";

    public static readonly IReadOnlyList<string> All =
    [
        P2A, P2M, Cr, Dr,
    ];
}

public static class DocTypes
{
    public const string SbiStatement = "sbi_statement";
    public const string AxisStatement = "axis_statement";
    public const string AxisCard = "axis_card";
    public const string SbiCard = "sbi_card";
    public const string IciciCard = "icici_card";
    public const string CdslCas = "cdsl_cas";
    public const string Payslip = "payslip";
    public const string Form16 = "form16";
    public const string EpfPassbook = "epf_passbook";
    public const string PpfStatement = "ppf_statement";
    public const string IndmoneyLrs = "indmoney_lrs";
    public const string IndmoneyWallet = "indmoney_wallet";
    public const string IndmoneyHoldings = "indmoney_holdings";
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All =
    [
        SbiStatement, AxisStatement, AxisCard, SbiCard, IciciCard, CdslCas, Payslip, Form16,
        EpfPassbook, PpfStatement, IndmoneyLrs, IndmoneyWallet, IndmoneyHoldings, Unknown,
    ];
}

public static class DocumentStatuses
{
    public const string Received = "received";
    public const string Parsing = "parsing";
    public const string Parsed = "parsed";
    public const string Committed = "committed";
    public const string Rejected = "rejected";
    public const string Undone = "undone";

    public static readonly IReadOnlyList<string> All =
    [
        Received, Parsing, Parsed, Committed, Rejected, Undone,
    ];
}

public static class CounterpartyKinds
{
    public const string Person = "person";
    public const string Merchant = "merchant";
    public const string OwnAccount = "own_account";
    public const string Employer = "employer";
    public const string Government = "government";
    public const string Institution = "institution";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        Person, Merchant, OwnAccount, Employer, Government, Institution, Other,
    ];
}

public static class RuleMatchFields
{
    public const string VpaPrefix = "vpa_prefix";
    public const string VpaExact = "vpa_exact";
    public const string NamePrefix = "name_prefix";
    public const string NameContains = "name_contains";
    public const string DescriptorContains = "descriptor_contains";
    public const string ReferenceExact = "reference_exact";
    public const string Channel = "channel";

    public static readonly IReadOnlyList<string> All =
    [
        VpaPrefix, VpaExact, NamePrefix, NameContains, DescriptorContains, ReferenceExact, Channel,
    ];
}

public static class LabelSources
{
    public const string Manual = "manual";
    public const string Llm = "llm";

    public static readonly IReadOnlyList<string> All =
    [
        Manual, Llm,
    ];
}

public static class TransferKinds
{
    public const string OwnAccount = "own_account";
    public const string CardPayment = "card_payment";
    public const string Investment = "investment";
    public const string Lrs = "lrs";
    public const string LoanGiven = "loan_given";
    public const string LoanRepaid = "loan_repaid";

    public static readonly IReadOnlyList<string> All =
    [
        OwnAccount, CardPayment, Investment, Lrs, LoanGiven, LoanRepaid,
    ];
}

public static class TransferStates
{
    public const string Unmatched = "unmatched";
    public const string Suggested = "suggested";
    public const string Confirmed = "confirmed";
    public const string Rejected = "rejected";

    public static readonly IReadOnlyList<string> All =
    [
        Unmatched, Suggested, Confirmed, Rejected,
    ];
}

public static class TransferMatchedOn
{
    public const string UpiRef = "upi_ref";
    public const string Window = "window";
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All =
    [
        UpiRef, Window, Manual,
    ];
}

public static class MonthCloseStates
{
    public const string Open = "open";
    public const string Closed = "closed";
    public const string ChangedAfterClose = "changed_after_close";

    public static readonly IReadOnlyList<string> All =
    [
        Open, Closed, ChangedAfterClose,
    ];
}

public static class AuditActors
{
    public const string Owner = "owner";
    public const string System = "system";
    public const string Deriver = "deriver";

    public static readonly IReadOnlyList<string> All =
    [
        Owner, System, Deriver,
    ];
}

public static class JobKinds
{
    public const string ParseDocument = "parse_document";
    public const string LlmExtract = "llm_extract";
    public const string CasParse = "cas_parse";
    public const string Backup = "backup";
    public const string Rederive = "rederive";

    public static readonly IReadOnlyList<string> All =
    [
        ParseDocument, LlmExtract, CasParse, Backup, Rederive,
    ];
}

public static class JobStatuses
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All =
    [
        Pending, Running, Done, Failed,
    ];
}

public static class BackupReasons
{
    public const string Scheduled = "scheduled";
    public const string PreImport = "pre_import";
    public const string PreMigrate = "pre_migrate";
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All =
    [
        Scheduled, PreImport, PreMigrate, Manual,
    ];
}

public static class BackupStatuses
{
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All =
    [
        Running, Done, Failed,
    ];
}

public static class FxSources
{
    public const string Statement = "statement";
    public const string Indmoney = "indmoney";
    public const string Manual = "manual";
    public const string Derived = "derived";

    public static readonly IReadOnlyList<string> All =
    [
        Statement, Indmoney, Manual, Derived,
    ];
}

public static class SystemNames
{
    public const string UnclassifiedCategory = "Unclassified";
    public const string OpeningBalanceCategory = "Opening balance";
    public const string SalaryCategory = "Salary";
    public const string IncomeTaxCategory = "Income tax (TDS)";
    public const string ProfessionalTaxCategory = "Professional tax";
    public const string CashNotItemisedCategory = "Cash, not itemised";

    public const string SalaryClearingAccount = "Salary clearing";
    public const string CardPaymentsInTransitAccount = "Card payments in transit";
    public const string TransfersInTransitAccount = "Transfers in transit";
}

public static class LlmCallOutcomes
{
    public const string Ok = "ok";
    public const string InvalidJson = "invalid_json";
    public const string RefusedSize = "refused_size";
    public const string HttpError = "http_error";

    public static readonly IReadOnlyList<string> All =
    [
        Ok, InvalidJson, RefusedSize, HttpError,
    ];
}

public static class LlmCallPurposes
{
    public const string ExtractCard = "extract_card";
    public const string ExtractPayslip = "extract_payslip";
    public const string ExtractForm16 = "extract_form16";
    public const string ExtractEpf = "extract_epf";
    public const string ExtractPpf = "extract_ppf";
    public const string OnboardBank = "onboard_bank";
    public const string DiffBank = "diff_bank";
    public const string Advise = "advise";
    public const string ChatKb = "chat_kb";

    public static readonly IReadOnlyList<string> All =
    [
        ExtractCard, ExtractPayslip, ExtractForm16, ExtractEpf, ExtractPpf,
        OnboardBank, DiffBank, Advise, ChatKb,
    ];
}

public static class ExtractionReviewStates
{
    public const string Open = "open";
    public const string Fixed = "fixed";
    public const string Discarded = "discarded";

    public static readonly IReadOnlyList<string> All =
    [
        Open, Fixed, Discarded,
    ];
}

public static class InstrumentKinds
{
    public const string StockIn = "stock_in";
    public const string Mf = "mf";
    public const string Etf = "etf";
    public const string StockUs = "stock_us";
    public const string Bond = "bond";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        StockIn, Mf, Etf, StockUs, Bond, Other,
    ];
}

public static class ValuationOrigins
{
    public const string Statement = "statement";
    public const string Estimate = "estimate";
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All =
    [
        Statement, Estimate, Manual,
    ];
}

public static class FixedDepositKinds
{
    public const string Fd = "fd";
    public const string Rd = "rd";

    public static readonly IReadOnlyList<string> All =
    [
        Fd, Rd,
    ];
}

public static class CompoundingFrequencies
{
    public const string Monthly = "monthly";
    public const string Quarterly = "quarterly";
    public const string HalfYearly = "half_yearly";
    public const string Yearly = "yearly";
    public const string AtMaturity = "at_maturity";

    public static readonly IReadOnlyList<string> All =
    [
        Monthly, Quarterly, HalfYearly, Yearly, AtMaturity,
    ];
}

public static class InsurancePolicyKinds
{
    public const string Term = "term";
    public const string Health = "health";
    public const string Vehicle = "vehicle";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        Term, Health, Vehicle, Other,
    ];
}

public static class PremiumFrequencies
{
    public const string Monthly = "monthly";
    public const string Quarterly = "quarterly";
    public const string HalfYearly = "half_yearly";
    public const string Yearly = "yearly";
    public const string Single = "single";

    public static readonly IReadOnlyList<string> All =
    [
        Monthly, Quarterly, HalfYearly, Yearly, Single,
    ];
}

public static class SipFrequencies
{
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
    public const string Quarterly = "quarterly";

    public static readonly IReadOnlyList<string> All =
    [
        Weekly, Monthly, Quarterly,
    ];
}

public static class RuleSplitModes
{
    public const string Fixed = "fixed";
    public const string Percent = "percent";

    public static readonly IReadOnlyList<string> All =
    [
        Fixed, Percent,
    ];
}

public static class MarketCapTiers
{
    public const string LargeCap = "large_cap";
    public const string MidCap = "mid_cap";
    public const string SmallCap = "small_cap";
    public const string MultiCap = "multi_cap";
    public const string International = "international";
    public const string Debt = "debt";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        LargeCap, MidCap, SmallCap, MultiCap, International, Debt, Other,
    ];
}

public static class CostAllocationKinds
{
    public const string Initial = "initial";
    public const string Buy = "buy";
    public const string Sell = "sell";
    public const string Adjustment = "adjustment";

    public static readonly IReadOnlyList<string> All =
    [
        Initial, Buy, Sell, Adjustment,
    ];
}

public static class HoldingCostSources
{
    public const string Statement = "statement";
    public const string Allocated = "allocated";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All =
    [
        Statement, Allocated, None,
    ];
}
