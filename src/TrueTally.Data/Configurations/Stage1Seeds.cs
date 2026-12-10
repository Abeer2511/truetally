using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Configurations;

internal static class Stage1Seeds
{
    private static readonly DateTimeOffset SeedTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly SeedOpeningDate = new(2026, 1, 1);

    public static AccountEntity[] Accounts() =>
    [
        ClearingAccount(1, SystemNames.SalaryClearingAccount),
        ClearingAccount(2, SystemNames.CardPaymentsInTransitAccount),
        ClearingAccount(3, SystemNames.TransfersInTransitAccount),
    ];

    public static CategoryEntity[] Categories() =>
    [
        // Suspense
        Category(1, CategoryKinds.Suspense, SystemNames.UnclassifiedCategory, Buckets.None, isSystem: true),

        // Equity
        Category(2, CategoryKinds.Equity, SystemNames.OpeningBalanceCategory, Buckets.None, isSystem: true),

        // Income
        Category(3, CategoryKinds.Income, SystemNames.SalaryCategory, Buckets.None, isSystem: true),
        Category(4, CategoryKinds.Income, "Interest", Buckets.None, isSystem: false),
        Category(5, CategoryKinds.Income, "Dividends", Buckets.None, isSystem: false),
        Category(6, CategoryKinds.Income, "Cashback and rewards", Buckets.None, isSystem: false),
        Category(7, CategoryKinds.Income, "Other income", Buckets.None, isSystem: false),

        // Tax
        Category(8, CategoryKinds.Tax, SystemNames.IncomeTaxCategory, Buckets.None, isSystem: true),
        Category(9, CategoryKinds.Tax, SystemNames.ProfessionalTaxCategory, Buckets.None, isSystem: true),

        // Expense: need
        Category(10, CategoryKinds.Expense, "Rent", Buckets.Need, isSystem: false),
        Category(11, CategoryKinds.Expense, "Groceries", Buckets.Need, isSystem: false),
        Category(12, CategoryKinds.Expense, "Utilities", Buckets.Need, isSystem: false),
        Category(13, CategoryKinds.Expense, "Mobile and internet", Buckets.Need, isSystem: false),
        Category(14, CategoryKinds.Expense, "Fuel", Buckets.Need, isSystem: false),
        Category(15, CategoryKinds.Expense, "Local transport", Buckets.Need, isSystem: false),
        Category(16, CategoryKinds.Expense, "Health and medicines", Buckets.Need, isSystem: false),
        Category(17, CategoryKinds.Expense, "Insurance premiums", Buckets.Need, isSystem: false),
        Category(18, CategoryKinds.Expense, "Education", Buckets.Need, isSystem: false),
        Category(19, CategoryKinds.Expense, "Loan interest", Buckets.Need, isSystem: false),
        Category(20, CategoryKinds.Expense, "Bank and card fees", Buckets.Need, isSystem: false),
        Category(21, CategoryKinds.Expense, "Family support", Buckets.Need, isSystem: false),

        // Expense: want
        Category(22, CategoryKinds.Expense, "Dining out", Buckets.Want, isSystem: false),
        Category(23, CategoryKinds.Expense, "Food delivery", Buckets.Want, isSystem: false),
        Category(24, CategoryKinds.Expense, "Shopping", Buckets.Want, isSystem: false),
        Category(25, CategoryKinds.Expense, "Entertainment", Buckets.Want, isSystem: false),
        Category(26, CategoryKinds.Expense, "Subscriptions", Buckets.Want, isSystem: false),
        Category(27, CategoryKinds.Expense, "Travel", Buckets.Want, isSystem: false),
        Category(28, CategoryKinds.Expense, "Personal care", Buckets.Want, isSystem: false),
        Category(29, CategoryKinds.Expense, "Gifts", Buckets.Want, isSystem: false),
        Category(30, CategoryKinds.Expense, SystemNames.CashNotItemisedCategory, Buckets.Want, isSystem: true),
    ];

    public static CounterpartyEntity[] Counterparties() =>
    [
        new CounterpartyEntity
        {
            Id = 1,
            DisplayName = "ATM",
            Kind = CounterpartyKinds.Other,
            DefaultCategoryId = 30,
            DefaultEntryKind = EntryKinds.Spend,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
        },
        new CounterpartyEntity
        {
            Id = 2,
            DisplayName = "CRED",
            Kind = CounterpartyKinds.Institution,
            DefaultEntryKind = EntryKinds.CardPayment,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
        },
    ];

    public static CounterpartyRuleEntity[] CounterpartyRules() =>
    [
        new CounterpartyRuleEntity
        {
            Id = 1,
            CounterpartyId = 1,
            MatchField = RuleMatchFields.Channel,
            Pattern = Channels.Atm,
            Priority = 100,
            IsSystem = true,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
        },
        new CounterpartyRuleEntity
        {
            Id = 2,
            CounterpartyId = 2,
            MatchField = RuleMatchFields.NamePrefix,
            Pattern = "CRED",
            Direction = LineDirections.Debit,
            Priority = 100,
            IsSystem = true,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
        },
        new CounterpartyRuleEntity
        {
            Id = 3,
            CounterpartyId = 2,
            MatchField = RuleMatchFields.VpaPrefix,
            Pattern = "cred.",
            Priority = 100,
            IsSystem = true,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
        },
    ];

    public static SettingEntity[] Settings() =>
    [
        Setting("analytics.split_50_30_20", """{"need":50,"want":30,"savings":20}"""),
        Setting("llm.monthly_cap_usd", "2.00"),
        Setting("llm.warn_ratio", "0.8"),
        Setting("llm.max_input_tokens_per_doc", "40000"),
        Setting("session.idle_minutes", "30"),
    ];

    private static AccountEntity ClearingAccount(int id, string name) => new()
    {
        Id = id,
        Kind = AccountKinds.Clearing,
        Name = name,
        Institution = Institutions.Self,
        Currency = "INR",
        OpeningDate = SeedOpeningDate,
        OpeningBalance = 0.00m,
        IsSpendingAccount = false,
        CreatedAt = SeedTimestamp,
        UpdatedAt = SeedTimestamp,
    };

    private static CategoryEntity Category(int id, string kind, string name, string bucket, bool isSystem) => new()
    {
        Id = id,
        Kind = kind,
        Name = name,
        DefaultBucket = bucket,
        IsSystem = isSystem,
        CreatedAt = SeedTimestamp,
        UpdatedAt = SeedTimestamp,
    };

    private static SettingEntity Setting(string key, string valueJson) => new()
    {
        Key = key,
        ValueJson = valueJson,
        CreatedAt = SeedTimestamp,
        UpdatedAt = SeedTimestamp,
    };
}
