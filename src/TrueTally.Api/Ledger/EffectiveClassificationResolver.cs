using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;
using TrueTally.Importers;

namespace TrueTally.Api.Ledger;

public sealed record ResolvedClassification(
    string LabelSource,
    int? RuleId,
    int? CounterpartyId,
    string EffectiveEntryKind,
    int? CategoryId,
    string? Bucket,
    StatementLineDeriveInput DeriveInput);

public sealed record ClassificationContext(
    IReadOnlyDictionary<int, CategoryEntity> CategoriesById,
    IReadOnlyDictionary<int, AccountEntity> AccountsById,
    IReadOnlyDictionary<int, CounterpartyEntity> CounterpartiesById,
    IReadOnlyList<MatchableCounterpartyRule> MatchableRules,
    DerivedSystemContext SystemContext,
    IReadOnlyDictionary<int, string?>? RuleSplitModesByRuleId = null,
    IReadOnlyDictionary<int, IReadOnlyList<CounterpartyRuleSplitEntity>>? RuleSplitsByRuleId = null);

/// <summary>
/// Resolves effective classification for a statement line:
/// manual label &gt; highest-priority active counterparty rule &gt; confirmed transfer link &gt; Unclassified.
/// </summary>
public static class EffectiveClassificationResolver
{
    public static async Task<ClassificationContext> LoadContextAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var counterpartiesById = await db.Counterparties
            .AsNoTracking()
            .ToDictionaryAsync(static cp => cp.Id, cancellationToken)
            .ConfigureAwait(false);

        var rawRules = await db.CounterpartyRules
            .AsNoTracking()
            .Where(static r => r.RetiredAt == null)
            .OrderBy(static r => r.Priority)
            .ThenByDescending(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var matchableRules = rawRules
            .Select(r => ToMatchableRule(r, counterpartiesById.GetValueOrDefault(r.CounterpartyId)))
            .ToList();

        var ruleSplitModesByRuleId = rawRules
            .ToDictionary(static r => r.Id, static r => r.SplitMode);

        var activeRuleIds = rawRules.Select(static r => r.Id).ToList();
        var ruleSplitsByRuleId = activeRuleIds.Count == 0
            ? new Dictionary<int, IReadOnlyList<CounterpartyRuleSplitEntity>>()
            : (await db.CounterpartyRuleSplits
                    .AsNoTracking()
                    .Where(s => activeRuleIds.Contains(s.RuleId))
                    .OrderBy(static s => s.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.RuleId)
                .ToDictionary(static g => g.Key, static g => (IReadOnlyList<CounterpartyRuleSplitEntity>)g.ToList());

        var systemContext = await StatementImportDataOperations
            .LoadDerivedSystemContextAsync(db, cancellationToken)
            .ConfigureAwait(false);

        return new ClassificationContext(
            CategoriesById: categoriesById,
            AccountsById: accountsById,
            CounterpartiesById: counterpartiesById,
            MatchableRules: matchableRules,
            SystemContext: systemContext,
            RuleSplitModesByRuleId: ruleSplitModesByRuleId,
            RuleSplitsByRuleId: ruleSplitsByRuleId);
    }

    public static MatchableStatementLine ToMatchableLine(StatementLineEntity line) =>
        new(
            LineId: line.Id,
            AccountId: line.AccountId,
            PostingDate: line.PostingDate,
            Direction: line.Direction,
            Description: line.Description,
            Channel: line.Channel,
            Reference: line.Reference,
            CounterpartyName: line.CounterpartyName,
            CounterpartyVpa: line.CounterpartyVpa,
            Amount: Money.FromDecimal(line.Amount));

    public static MatchableCounterpartyRule ToMatchableRule(
        CounterpartyRuleEntity rule,
        CounterpartyEntity? counterparty) =>
        new(
            Id: rule.Id,
            CounterpartyId: rule.CounterpartyId,
            MatchField: rule.MatchField,
            Pattern: rule.Pattern,
            AccountId: rule.AccountId,
            Direction: rule.Direction,
            Priority: rule.Priority,
            EffectiveFrom: rule.EffectiveFrom,
            Retired: rule.RetiredAt is not null,
            CounterpartyArchived: counterparty?.ArchivedAt is not null,
            Amount: rule.Amount is decimal amt ? Money.FromDecimal(amt) : null);

    public static ResolvedClassification Resolve(
        StatementLineEntity line,
        LabelEntity? manualLabel,
        IReadOnlyList<LabelSplitEntity> manualSplits,
        ClassificationContext ctx,
        TransferLinkEntity? confirmedTransfer = null,
        AccountEntity? confirmedLoanTargetAccount = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(manualSplits);
        ArgumentNullException.ThrowIfNull(ctx);

        var lineAccount = ctx.AccountsById[line.AccountId];

        if (manualLabel is not null)
        {
            var deriveInput = LineLabelService.BuildDeriveInputFromLabel(
                line,
                lineAccount.Kind,
                manualLabel,
                manualSplits,
                ctx.CategoriesById,
                ctx.AccountsById,
                ctx.CounterpartiesById,
                ctx.SystemContext);

            var resolvedKind = SafeResolveEntryKind(deriveInput);
            var effectiveBucket = manualLabel.Bucket;
            if (string.IsNullOrWhiteSpace(effectiveBucket)
                && deriveInput.Category is { } manualCat)
            {
                effectiveBucket = manualCat.DefaultBucket;
            }

            return new ResolvedClassification(
                LabelSource: "manual",
                RuleId: null,
                CounterpartyId: manualLabel.CounterpartyId,
                EffectiveEntryKind: resolvedKind,
                CategoryId: deriveInput.Category?.Id ?? manualLabel.CategoryId,
                Bucket: effectiveBucket,
                DeriveInput: deriveInput);
        }

        var winningRule = CounterpartyRuleMatcher.FindWinningRule(ToMatchableLine(line), ctx.MatchableRules);
        if (winningRule is not null
            && ctx.CounterpartiesById.TryGetValue(winningRule.CounterpartyId, out var counterparty)
            && counterparty.ArchivedAt is null)
        {
            StatementLineDeriveInput deriveInput;
            if (ctx.RuleSplitsByRuleId is not null
                && ctx.RuleSplitsByRuleId.TryGetValue(winningRule.Id, out var ruleSplits)
                && ruleSplits.Count > 0
                && ctx.RuleSplitModesByRuleId is not null
                && ctx.RuleSplitModesByRuleId.TryGetValue(winningRule.Id, out var splitMode)
                && splitMode is not null
                && TryBuildDeriveInputFromRuleSplits(line, lineAccount.Kind, counterparty, splitMode, ruleSplits, ctx, out var splitInput))
            {
                deriveInput = splitInput;
            }
            else
            {
                deriveInput = BuildDeriveInputFromCounterparty(line, lineAccount.Kind, counterparty, ctx);
            }

            var resolvedKind = SafeResolveEntryKind(deriveInput);
            var effectiveBucket = deriveInput.BucketOverride
                ?? deriveInput.Category?.DefaultBucket;

            return new ResolvedClassification(
                LabelSource: "rule",
                RuleId: winningRule.Id,
                CounterpartyId: counterparty.Id,
                EffectiveEntryKind: resolvedKind,
                CategoryId: deriveInput.Category?.Id,
                Bucket: effectiveBucket,
                DeriveInput: deriveInput);
        }

        if (confirmedTransfer is not null && confirmedTransfer.State == TransferStates.Confirmed)
        {
            var deriveInput = BuildDeriveInputFromConfirmedTransfer(
                line,
                lineAccount.Kind,
                confirmedTransfer,
                confirmedLoanTargetAccount,
                ctx.SystemContext);

            return new ResolvedClassification(
                LabelSource: "none",
                RuleId: null,
                CounterpartyId: null,
                EffectiveEntryKind: deriveInput.EffectiveEntryKind ?? EntryKinds.Unclassified,
                CategoryId: null,
                Bucket: null,
                DeriveInput: deriveInput);
        }

        var parserAuto = TryResolveParserAutoClassification(line, lineAccount.Kind, ctx);
        if (parserAuto is not null)
        {
            return parserAuto;
        }

        var fallbackInput = new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: lineAccount.Kind,
            PostingDate: line.PostingDate,
            LineAmount: Money.FromDecimal(line.Amount),
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: EntryKinds.Unclassified,
            Category: null,
            BucketOverride: null,
            Splits: [],
            System: ctx.SystemContext);

        return new ResolvedClassification(
            LabelSource: "none",
            RuleId: null,
            CounterpartyId: null,
            EffectiveEntryKind: EntryKinds.Unclassified,
            CategoryId: null,
            Bucket: null,
            DeriveInput: fallbackInput);
    }

    private static bool TryBuildDeriveInputFromRuleSplits(
        StatementLineEntity line,
        string accountKind,
        CounterpartyEntity counterparty,
        string splitMode,
        IReadOnlyList<CounterpartyRuleSplitEntity> ruleSplits,
        ClassificationContext ctx,
        out StatementLineDeriveInput deriveInput)
    {
        deriveInput = null!;
        var lineMoney = Money.FromDecimal(line.Amount);
        IReadOnlyList<Money> amounts;

        if (string.Equals(splitMode, RuleSplitModes.Fixed, StringComparison.Ordinal))
        {
            if (ruleSplits.Any(static s => s.Amount is null or <= 0m))
            {
                return false;
            }

            var fixedAmounts = ruleSplits.Select(static s => Money.FromDecimal(s.Amount!.Value)).ToList();
            if (Money.Sum(fixedAmounts) != lineMoney)
            {
                return false;
            }

            amounts = fixedAmounts;
        }
        else if (string.Equals(splitMode, RuleSplitModes.Percent, StringComparison.Ordinal))
        {
            if (ruleSplits.Any(static s => s.Percent is null or <= 0m))
            {
                return false;
            }

            try
            {
                amounts = CounterpartyRuleSplitAllocator.AllocateByPercent(
                    lineMoney,
                    ruleSplits.Select(static s => s.Percent!.Value).ToList());
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        var derivedSplits = new List<DerivedSplitInput>(ruleSplits.Count);
        var hasCategory = false;
        var hasAccount = false;
        var allIncomeCats = true;
        var allExpenseOrTaxCats = true;

        for (var i = 0; i < ruleSplits.Count; i++)
        {
            var row = ruleSplits[i];
            if (row.CategoryId is int catId)
            {
                if (!ctx.CategoriesById.TryGetValue(catId, out var cat))
                {
                    return false;
                }

                hasCategory = true;
                if (cat.Kind != CategoryKinds.Income)
                {
                    allIncomeCats = false;
                }

                if (cat.Kind is not (CategoryKinds.Expense or CategoryKinds.Tax))
                {
                    allExpenseOrTaxCats = false;
                }

                derivedSplits.Add(new DerivedSplitInput(
                    Category: new DerivedCategoryRef(cat.Id, cat.Kind, cat.Name, cat.DefaultBucket),
                    Account: null,
                    Amount: amounts[i],
                    BucketOverride: row.Bucket));
            }
            else if (row.AccountId is int accId)
            {
                if (!ctx.AccountsById.TryGetValue(accId, out var acc))
                {
                    return false;
                }

                hasAccount = true;
                derivedSplits.Add(new DerivedSplitInput(
                    Category: null,
                    Account: new DerivedAccountRef(acc.Id, acc.Kind),
                    Amount: amounts[i],
                    BucketOverride: null));
            }
            else
            {
                return false;
            }
        }

        string effectiveKind;
        if (hasCategory && hasAccount)
        {
            effectiveKind = line.Direction == LineDirections.Debit
                ? (counterparty.DefaultEntryKind is EntryKinds.Spend or EntryKinds.Transfer
                    ? counterparty.DefaultEntryKind
                    : EntryKinds.Spend)
                : EntryKinds.Transfer;
        }
        else if (hasAccount && !hasCategory)
        {
            effectiveKind = counterparty.DefaultEntryKind is EntryKinds.Investment or EntryKinds.Transfer or EntryKinds.CardPayment
                ? counterparty.DefaultEntryKind
                : EntryKinds.Transfer;
        }
        else if (allExpenseOrTaxCats)
        {
            effectiveKind = line.Direction == LineDirections.Debit ? EntryKinds.Spend : EntryKinds.Refund;
        }
        else if (allIncomeCats)
        {
            effectiveKind = EntryKinds.Income;
        }
        else
        {
            effectiveKind = counterparty.DefaultEntryKind ?? EntryKinds.Spend;
        }

        deriveInput = new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: accountKind,
            PostingDate: line.PostingDate,
            LineAmount: lineMoney,
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: effectiveKind,
            Category: null,
            BucketOverride: null,
            Splits: derivedSplits,
            System: ctx.SystemContext);

        return true;
    }

    public static StatementLineDeriveInput BuildDeriveInputFromCounterparty(
        StatementLineEntity line,
        string accountKind,
        CounterpartyEntity counterparty,
        ClassificationContext ctx)
    {
        var money = Money.FromDecimal(line.Amount);
        var defaultCat = counterparty.DefaultCategoryId is int catId
            && ctx.CategoriesById.TryGetValue(catId, out var foundCat)
            && foundCat.ArchivedAt is null
            ? foundCat
            : null;

        var desiredKind = counterparty.DefaultEntryKind;
        if (desiredKind is null)
        {
            if (defaultCat is not null)
            {
                desiredKind = (line.Direction, defaultCat.Kind) switch
                {
                    (LineDirections.Debit, CategoryKinds.Expense or CategoryKinds.Tax) => EntryKinds.Spend,
                    (LineDirections.Credit, CategoryKinds.Income) => EntryKinds.Income,
                    (LineDirections.Credit, CategoryKinds.Expense) => EntryKinds.Refund,
                    _ => EntryKinds.Unclassified,
                };
            }
            else if (counterparty.Kind == CounterpartyKinds.Employer && line.Direction == LineDirections.Credit)
            {
                desiredKind = EntryKinds.Income;
            }
            else if (counterparty.Kind == CounterpartyKinds.OwnAccount)
            {
                desiredKind = EntryKinds.Transfer;
            }
            else
            {
                desiredKind = EntryKinds.Unclassified;
            }
        }

        if (desiredKind is EntryKinds.Transfer or EntryKinds.Investment or EntryKinds.CardPayment)
        {
            var splits = new List<DerivedSplitInput>();
            if (desiredKind != EntryKinds.CardPayment
                && counterparty.OwnAccountId is int ownAccId
                && ctx.AccountsById.TryGetValue(ownAccId, out var ownAcc)
                && ownAcc.ArchivedAt is null
                && ownAcc.Kind is AccountKinds.MoneyLent or AccountKinds.Cash)
            {
                splits.Add(new DerivedSplitInput(
                    Category: null,
                    Account: new DerivedAccountRef(ownAcc.Id, ownAcc.Kind),
                    Amount: money,
                    BucketOverride: null));
            }

            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: money,
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: desiredKind,
                Category: null,
                BucketOverride: null,
                Splits: splits,
                System: ctx.SystemContext);
        }

        if (desiredKind == EntryKinds.Income && line.Direction == LineDirections.Credit)
        {
            // D-056: Salary credits from an employer counterparty clear through Salary clearing.
            if (counterparty.Kind == CounterpartyKinds.Employer
                && (defaultCat is null || defaultCat.Name == SystemNames.SalaryCategory))
            {
                return new StatementLineDeriveInput(
                    StatementLineId: line.Id,
                    AccountId: line.AccountId,
                    AccountKind: accountKind,
                    PostingDate: line.PostingDate,
                    LineAmount: money,
                    Direction: line.Direction,
                    LineDescription: line.Description,
                    EffectiveEntryKind: EntryKinds.Income,
                    Category: null,
                    BucketOverride: null,
                    Splits: [],
                    System: ctx.SystemContext,
                    UseSalaryClearing: true);
            }

            if (defaultCat is { Kind: CategoryKinds.Income })
            {
                return new StatementLineDeriveInput(
                    StatementLineId: line.Id,
                    AccountId: line.AccountId,
                    AccountKind: accountKind,
                    PostingDate: line.PostingDate,
                    LineAmount: money,
                    Direction: line.Direction,
                    LineDescription: line.Description,
                    EffectiveEntryKind: EntryKinds.Income,
                    Category: new DerivedCategoryRef(defaultCat.Id, defaultCat.Kind, defaultCat.Name, defaultCat.DefaultBucket),
                    BucketOverride: null,
                    Splits: [],
                    System: ctx.SystemContext);
            }
        }

        if (desiredKind == EntryKinds.Spend
            && line.Direction == LineDirections.Debit
            && defaultCat is { Kind: CategoryKinds.Expense or CategoryKinds.Tax })
        {
            var bucket = defaultCat.Kind == CategoryKinds.Expense ? counterparty.DefaultBucket : null;
            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: money,
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: EntryKinds.Spend,
                Category: new DerivedCategoryRef(defaultCat.Id, defaultCat.Kind, defaultCat.Name, defaultCat.DefaultBucket),
                BucketOverride: bucket,
                Splits: [],
                System: ctx.SystemContext);
        }

        if (desiredKind == EntryKinds.Refund
            && line.Direction == LineDirections.Credit
            && defaultCat is { Kind: CategoryKinds.Expense })
        {
            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: money,
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: EntryKinds.Refund,
                Category: new DerivedCategoryRef(defaultCat.Id, defaultCat.Kind, defaultCat.Name, defaultCat.DefaultBucket),
                BucketOverride: counterparty.DefaultBucket,
                Splits: [],
                System: ctx.SystemContext);
        }

        return new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: accountKind,
            PostingDate: line.PostingDate,
            LineAmount: money,
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: EntryKinds.Unclassified,
            Category: null,
            BucketOverride: null,
            Splits: [],
            System: ctx.SystemContext);
    }

    public static StatementLineDeriveInput BuildDeriveInputFromConfirmedTransfer(
        StatementLineEntity line,
        string accountKind,
        TransferLinkEntity link,
        AccountEntity? loanTargetAccount,
        DerivedSystemContext systemContext)
    {
        var money = Money.FromDecimal(line.Amount);
        var entryKind = link.Kind switch
        {
            TransferKinds.CardPayment => EntryKinds.CardPayment,
            TransferKinds.Investment or TransferKinds.Lrs => EntryKinds.Investment,
            _ => EntryKinds.Transfer,
        };

        IReadOnlyList<DerivedSplitInput> splits = [];
        if (link.Kind is TransferKinds.LoanGiven or TransferKinds.LoanRepaid
            && loanTargetAccount is not null
            && loanTargetAccount.Kind == AccountKinds.MoneyLent)
        {
            splits =
            [
                new DerivedSplitInput(
                    Category: null,
                    Account: new DerivedAccountRef(loanTargetAccount.Id, loanTargetAccount.Kind),
                    Amount: money,
                    BucketOverride: null),
            ];
        }

        return new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: accountKind,
            PostingDate: line.PostingDate,
            LineAmount: money,
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: entryKind,
            Category: null,
            BucketOverride: null,
            Splits: splits,
            System: systemContext);
    }

    public static bool DerivedEntriesMatch(
        EntryEntity? existingEntry,
        IReadOnlyList<PostingEntity> existingPostings,
        BuiltEntry target)
    {
        if (existingEntry is null || !existingEntry.Posted)
        {
            return false;
        }

        if (!string.Equals(existingEntry.Kind, target.Kind, StringComparison.Ordinal)
            || existingEntry.EntryDate != target.EntryDate
            || !string.Equals(existingEntry.Description, target.Description, StringComparison.Ordinal))
        {
            return false;
        }

        if (existingPostings.Count != target.Postings.Count)
        {
            return false;
        }

        var existingNormalized = existingPostings
            .Select(static p => (p.AccountId, p.CategoryId, p.Amount, p.BucketOverride))
            .OrderBy(static p => p.AccountId ?? -1)
            .ThenBy(static p => p.CategoryId ?? -1)
            .ThenBy(static p => p.Amount)
            .ThenBy(static p => p.BucketOverride ?? string.Empty, StringComparer.Ordinal)
            .ToList();

        var targetNormalized = target.Postings
            .Select(static p => (
                AccountId: p.Target is PostingTarget.Account a ? (int?)a.AccountId : null,
                CategoryId: p.Target is PostingTarget.Category c ? (int?)c.CategoryId : null,
                Amount: p.Amount.Amount,
                BucketOverride: p.BucketOverride))
            .OrderBy(static p => p.AccountId ?? -1)
            .ThenBy(static p => p.CategoryId ?? -1)
            .ThenBy(static p => p.Amount)
            .ThenBy(static p => p.BucketOverride ?? string.Empty, StringComparer.Ordinal)
            .ToList();

        return existingNormalized.SequenceEqual(targetNormalized);
    }

    public static StatementLineDeriveInput WithExistingForeignFx(
        StatementLineEntity line,
        StatementLineDeriveInput deriveInput,
        IReadOnlyList<PostingEntity> existingPostings)
    {
        if (string.Equals(line.Currency, "INR", StringComparison.OrdinalIgnoreCase)
            || deriveInput.InrOverrideAmount is not null)
        {
            return deriveInput;
        }

        var fxPosting = existingPostings.FirstOrDefault(p =>
            p.AccountId == line.AccountId
            && p.OriginalAmount is not null
            && p.OriginalCurrency is not null
            && p.FxRate is not null);

        if (fxPosting is null || fxPosting.Amount == 0m)
        {
            return deriveInput;
        }

        var inrAbs = Money.FromDecimal(Math.Abs(fxPosting.Amount));
        var fxDetails = new FxDetails(
            fxPosting.OriginalAmount!.Value,
            fxPosting.OriginalCurrency!,
            fxPosting.FxRate!.Value,
            fxPosting.FxSource ?? FxSources.Derived);

        return deriveInput with
        {
            InrOverrideAmount = inrAbs,
            AccountFx = fxDetails,
        };
    }

    public static async Task<StatementLineDeriveInput> WithExistingForeignFxAsync(
        TrueTallyDbContext db,
        StatementLineEntity line,
        StatementLineDeriveInput deriveInput,
        CancellationToken cancellationToken)
    {
        if (string.Equals(line.Currency, "INR", StringComparison.OrdinalIgnoreCase)
            || deriveInput.InrOverrideAmount is not null)
        {
            return deriveInput;
        }

        var entryId = await db.Entries
            .AsNoTracking()
            .Where(e => e.StatementLineId == line.Id)
            .Select(static e => (long?)e.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (entryId is null)
        {
            return deriveInput;
        }

        var postings = await db.Postings
            .AsNoTracking()
            .Where(p => p.EntryId == entryId.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return WithExistingForeignFx(line, deriveInput, postings);
    }

    /// <summary>
    /// Returns true when an unlabelled line is already classified by an active counterparty rule
    /// or a deterministic parser classification (such as INDmoney wallet cashflows or LRS transfers).
    /// </summary>
    public static bool IsAutoClassifiedByRuleOrParser(
        StatementLineEntity line,
        ClassificationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(ctx);

        if (CounterpartyRuleMatcher.FindWinningRule(ToMatchableLine(line), ctx.MatchableRules) is not null)
        {
            return true;
        }

        return IsAutoClassifiedByParser(line);
    }

    /// <summary>
    /// Returns true when the statement line comes from a parser whose rows carry deterministic
    /// built-in classification (INDmoney wallet cashflows and LRS funding transfers).
    /// </summary>
    public static bool IsAutoClassifiedByParser(StatementLineEntity line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return string.Equals(line.ParserName, IndmoneyWalletParser.ParserName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(line.ParserName, IndmoneyLrsParser.ParserName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves deterministic target entry kind and category for an INDmoney wallet cashflow line.
    /// </summary>
    public static (string EntryKind, CategoryEntity? Category) ResolveWalletCashflowTarget(
        StatementLineEntity line,
        IEnumerable<CategoryEntity> categories)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(categories);

        var categoryList = categories as IReadOnlyCollection<CategoryEntity> ?? categories.ToList();
        var refCode = line.Reference ?? string.Empty;
        if (refCode.Equals("IND-DIVIDEND", StringComparison.OrdinalIgnoreCase))
        {
            var cat = categoryList.FirstOrDefault(static c => c.Kind == CategoryKinds.Income && c.Name == "Dividends")
                ?? FindFallbackCategory(categoryList, CategoryKinds.Income, "Other income");
            return (EntryKinds.Income, cat);
        }

        if (refCode.Equals("IND-DIVIDEND_TAX", StringComparison.OrdinalIgnoreCase))
        {
            var cat = categoryList.FirstOrDefault(static c => c.Kind == CategoryKinds.Tax && c.Name == SystemNames.IncomeTaxCategory)
                ?? FindFallbackCategory(categoryList, CategoryKinds.Expense, "Bank and card fees");
            return (EntryKinds.Spend, cat);
        }

        if (line.Direction == LineDirections.Credit)
        {
            return (EntryKinds.Income, FindFallbackCategory(categoryList, CategoryKinds.Income, "Other income"));
        }

        return (EntryKinds.Spend, FindFallbackCategory(categoryList, CategoryKinds.Expense, "Bank and card fees"));
    }

    private static CategoryEntity? FindFallbackCategory(
        IReadOnlyCollection<CategoryEntity> categories,
        string kind,
        string preferredName) =>
        categories.FirstOrDefault(c => c.Kind == kind && c.Name == preferredName)
        ?? categories.Where(c => c.Kind == kind && c.ArchivedAt == null).OrderBy(static c => c.Id).FirstOrDefault()
        ?? categories.Where(c => c.Kind == kind).OrderBy(static c => c.Id).FirstOrDefault();

    private static ResolvedClassification? TryResolveParserAutoClassification(
        StatementLineEntity line,
        string accountKind,
        ClassificationContext ctx)
    {
        if (string.Equals(line.ParserName, IndmoneyWalletParser.ParserName, StringComparison.OrdinalIgnoreCase))
        {
            var (entryKind, category) = ResolveWalletCashflowTarget(line, ctx.CategoriesById.Values);
            if (category is null)
            {
                return null;
            }

            var categoryRef = new DerivedCategoryRef(category.Id, category.Kind, category.Name, category.DefaultBucket);
            var deriveInput = new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: Money.FromDecimal(line.Amount),
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: entryKind,
                Category: categoryRef,
                BucketOverride: null,
                Splits: [],
                System: ctx.SystemContext);

            return new ResolvedClassification(
                LabelSource: "rule",
                RuleId: null,
                CounterpartyId: null,
                EffectiveEntryKind: SafeResolveEntryKind(deriveInput),
                CategoryId: category.Id,
                Bucket: category.DefaultBucket,
                DeriveInput: deriveInput);
        }

        if (string.Equals(line.ParserName, IndmoneyLrsParser.ParserName, StringComparison.OrdinalIgnoreCase))
        {
            var deriveInput = new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: Money.FromDecimal(line.Amount),
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: EntryKinds.Transfer,
                Category: null,
                BucketOverride: null,
                Splits: [],
                System: ctx.SystemContext);

            return new ResolvedClassification(
                LabelSource: "rule",
                RuleId: null,
                CounterpartyId: null,
                EffectiveEntryKind: EntryKinds.Transfer,
                CategoryId: null,
                Bucket: null,
                DeriveInput: deriveInput);
        }

        return null;
    }

    private static string SafeResolveEntryKind(StatementLineDeriveInput input)
    {
        try
        {
            return StatementLineDeriver.ResolveEntryKind(input);
        }
        catch (InvalidOperationException)
        {
            return EntryKinds.Unclassified;
        }
    }
}
