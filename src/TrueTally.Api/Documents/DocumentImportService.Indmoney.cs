using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;
using TrueTally.Importers;

namespace TrueTally.Api.Documents;

public sealed partial class DocumentImportService
{
    private const string LrsFeeKeyPrefix = "lrs_fee|";

    internal static async Task<IReadOnlyDictionary<string, RebuiltWalletHolding>> RebuildCommittedIndmoneyWalletHoldingsAsync(
        TrueTallyDbContext db,
        int? accountId,
        CancellationToken cancellationToken)
    {
        var walletDocsQuery = db.SourceDocuments
            .AsNoTracking()
            .Where(d => d.DocType == DocTypes.IndmoneyWallet && d.Status == DocumentStatuses.Committed);

        if (accountId is int aid)
        {
            walletDocsQuery = walletDocsQuery.Where(d => d.AccountId == aid || d.AccountId == null);
        }

        var walletDocIds = await walletDocsQuery
            .OrderBy(static d => d.Id)
            .Select(static d => d.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (walletDocIds.Count == 0)
        {
            return new Dictionary<string, RebuiltWalletHolding>(StringComparer.OrdinalIgnoreCase);
        }

        var contents = await db.SourceDocumentContents
            .AsNoTracking()
            .Where(c => walletDocIds.Contains(c.SourceDocumentId))
            .OrderBy(static c => c.SourceDocumentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var statements = new List<IndmoneyWalletStatement>(contents.Count);
        foreach (var content in contents)
        {
            try
            {
                statements.Add(IndmoneyWalletParser.ParseWorkbook(content.Content));
            }
            catch (StatementParseException)
            {
                // Ignore corrupt historical wallet bytes rather than blocking other checks.
            }
        }

        return IndmoneyWalletParser.RebuildHoldingsByTicker(statements);
    }

    private async Task<(bool Handled, int? PageCount, int SectionCount, int LineCount, int RoundingAdjustmentCount)> TryParseIndmoneyDocumentAsync(
        TrueTallyDbContext db,
        SourceDocumentEntity doc,
        byte[] bytes,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var isIndmoneyDocType = doc.DocType is DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings
            || doc.SelectedDocType is DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings;
        var looksLikeXlsx = (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04)
            || doc.OriginalFilename.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

        if (!isIndmoneyDocType && !looksLikeXlsx)
        {
            return (false, null, 0, 0, 0);
        }

        var detectedType = DocumentTypeDetector.DetectXlsxDocType(bytes);
        doc.DetectedDocType = detectedType;
        var effectiveType = doc.SelectedDocType
            ?? (doc.DocType != DocTypes.Unknown ? doc.DocType : detectedType);
        doc.DocType = effectiveType;

        switch (effectiveType)
        {
            case DocTypes.IndmoneyLrs:
            {
                var lrs = IndmoneyLrsParser.ParseWorkbook(bytes);
                var parsed = IndmoneyLrsParser.ToParsedStatement(lrs);
                var stageSummary = await StageParsedStatementAsync(db, doc, parsed, now, cancellationToken)
                    .ConfigureAwait(false);
                if (stageSummary is null)
                {
                    await RejectDocumentAsync(db, doc, "no_statement_table", "no_statement_table at document", "document", cancellationToken)
                        .ConfigureAwait(false);
                    throw new JobFailureException("no_statement_table", "no_statement_table at document");
                }

                return (true, parsed.PageCount, stageSummary.Value.SectionCount, stageSummary.Value.LineCount, stageSummary.Value.RoundingAdjustmentCount);
            }

            case DocTypes.IndmoneyWallet:
            {
                var wallet = IndmoneyWalletParser.ParseWorkbook(bytes);
                var parsed = IndmoneyWalletParser.ToParsedStatement(wallet);
                var stageSummary = await StageParsedStatementAsync(db, doc, parsed, now, cancellationToken)
                    .ConfigureAwait(false);
                if (stageSummary is null)
                {
                    await RejectDocumentAsync(db, doc, "no_statement_table", "no_statement_table at document", "document", cancellationToken)
                        .ConfigureAwait(false);
                    throw new JobFailureException("no_statement_table", "no_statement_table at document");
                }

                return (true, parsed.PageCount, stageSummary.Value.SectionCount, stageSummary.Value.LineCount, stageSummary.Value.RoundingAdjustmentCount);
            }

            case DocTypes.IndmoneyHoldings:
            {
                var holdings = IndmoneyHoldingsParser.ParseWorkbook(bytes);
                var accountHint = doc.SelectedAccountId
                    ?? await ResolveSingleUsBrokerAccountIdAsync(db, cancellationToken).ConfigureAwait(false);
                var rebuiltWallet = await RebuildCommittedIndmoneyWalletHoldingsAsync(db, accountHint, cancellationToken)
                    .ConfigureAwait(false);
                var check = IndmoneyHoldingsParser.Verify(holdings, rebuiltWallet);

                if (!check.Passed)
                {
                    await extractionReviewService.CreateOpenReviewAsync(
                        doc.Id,
                        llmCallId: null,
                        IndmoneyHoldingsParser.SerializeReviewJson(holdings),
                        check.FailedCheck ?? "holdings_wallet_reconciliation",
                        check.FailedDetail ?? "holdings_wallet_reconciliation at document",
                        cancellationToken).ConfigureAwait(false);

                    return (true, 1, 0, 0, 0);
                }

                var parsed = IndmoneyHoldingsParser.ToParsedStatement(holdings);
                var stageSummary = await StageParsedStatementAsync(db, doc, parsed, now, cancellationToken)
                    .ConfigureAwait(false);
                if (stageSummary is null)
                {
                    await RejectDocumentAsync(db, doc, "no_statement_table", "no_statement_table at document", "document", cancellationToken)
                        .ConfigureAwait(false);
                    throw new JobFailureException("no_statement_table", "no_statement_table at document");
                }

                return (true, parsed.PageCount, stageSummary.Value.SectionCount, stageSummary.Value.LineCount, stageSummary.Value.RoundingAdjustmentCount);
            }

            default:
                await RejectDocumentAsync(db, doc, "unknown_layout", "unknown_layout at document", "document", cancellationToken)
                    .ConfigureAwait(false);
                throw new JobFailureException("unknown_layout", "unknown_layout at document");
        }
    }

    private static async Task<int?> ResolveSingleUsBrokerAccountIdAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var activeUsBrokers = await db.Accounts
            .AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.Kind == AccountKinds.UsBroker)
            .OrderBy(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var indmoneyBrokers = activeUsBrokers
            .Where(static a => a.Institution == Institutions.Indmoney)
            .ToList();

        if (indmoneyBrokers.Count == 1)
        {
            return indmoneyBrokers[0].Id;
        }

        return activeUsBrokers.Count == 1 ? activeUsBrokers[0].Id : null;
    }

    private async Task<ImportResultDto> CommitIndmoneyHoldingsAsync(
        int documentId,
        CommitImportInput? input,
        int targetAccountId,
        AccountEntity targetAccount,
        CancellationToken cancellationToken)
    {
        if (input?.UsdInrRate is not decimal usdInrRate || usdInrRate <= 0m)
        {
            throw new DocumentImportProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Please enter a positive USD to INR rate for this INDmoney holdings snapshot.");
        }

        IndmoneyHoldingsStatement holdings;
        await using (var readDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var fixedReview = await readDb.ExtractionReviews
                .AsNoTracking()
                .Where(r => r.DocumentId == documentId && r.State == ExtractionReviewStates.Fixed)
                .OrderByDescending(static r => r.Id)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (fixedReview is not null && IndmoneyHoldingsParser.TryParseReviewJson(fixedReview.ExtractedJson, out var reviewedHoldings) && reviewedHoldings is not null)
            {
                holdings = reviewedHoldings;
            }
            else
            {
                var content = await readDb.SourceDocumentContents
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new DocumentImportProblemException(404, "not_found", "Document bytes could not be found.");

                holdings = IndmoneyHoldingsParser.ParseWorkbook(content.Content);
            }
        }

        await backupService.RunBackupAsync(BackupReasons.PreImport, cancellationToken).ConfigureAwait(false);

        await using var writeDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await writeDb.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var docToCommit = await writeDb.SourceDocuments
            .FirstAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var existingInstruments = await writeDb.Instruments
            .Where(i => i.Kind == InstrumentKinds.StockUs && i.Currency == "USD")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var instrumentBySymbol = existingInstruments
            .Where(static i => !string.IsNullOrWhiteSpace(i.Symbol))
            .GroupBy(static i => i.Symbol!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        var existingSnapshots = await writeDb.ValuationSnapshots
            .Where(v => v.AccountId == targetAccountId
                && v.AsOf == holdings.AsOfDate
                && v.Origin == ValuationOrigins.Statement
                && v.InstrumentId != null)
            .ToDictionaryAsync(static v => v.InstrumentId!.Value, cancellationToken)
            .ConfigureAwait(false);

        decimal totalMarketUsd = 0m;
        var snapshotsSaved = 0;

        foreach (var row in holdings.Rows)
        {
            totalMarketUsd += row.MarketValueUsd;

            if (!instrumentBySymbol.TryGetValue(row.Symbol, out var instrument))
            {
                instrument = new InstrumentEntity
                {
                    Kind = InstrumentKinds.StockUs,
                    Symbol = row.Symbol,
                    Isin = null,
                    Name = Truncate(row.Name, 150),
                    Currency = "USD",
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                writeDb.Instruments.Add(instrument);
                await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                instrumentBySymbol[row.Symbol] = instrument;
            }

            var valueInr = decimal.Round(row.MarketValueUsd * usdInrRate, 2, MidpointRounding.AwayFromZero);
            var costInr = decimal.Round(row.InvestedUsd * usdInrRate, 2, MidpointRounding.AwayFromZero);

            if (existingSnapshots.TryGetValue(instrument.Id, out var existing))
            {
                existing.Units = row.Quantity;
                existing.Price = row.MarketPriceUsd;
                existing.Value = row.MarketValueUsd;
                existing.Currency = "USD";
                existing.ValueInr = valueInr;
                existing.FxRate = usdInrRate;
                existing.FxSource = FxSources.Manual;
                existing.CostInr = costInr;
                existing.DocumentId = documentId;
                existing.UpdatedAt = now;
            }
            else
            {
                writeDb.ValuationSnapshots.Add(new ValuationSnapshotEntity
                {
                    AccountId = targetAccountId,
                    InstrumentId = instrument.Id,
                    AsOf = holdings.AsOfDate,
                    Units = row.Quantity,
                    Price = row.MarketPriceUsd,
                    Value = row.MarketValueUsd,
                    Currency = "USD",
                    ValueInr = valueInr,
                    FxRate = usdInrRate,
                    FxSource = FxSources.Manual,
                    CostInr = costInr,
                    Origin = ValuationOrigins.Statement,
                    DocumentId = documentId,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }

            snapshotsSaved++;
        }

        writeDb.StatementPeriods.Add(new StatementPeriodEntity
        {
            AccountId = targetAccountId,
            DocumentId = documentId,
            PeriodStart = holdings.AsOfDate,
            PeriodEnd = holdings.AsOfDate,
            OpeningBalance = 0m,
            ClosingBalance = decimal.Round(totalMarketUsd, 2, MidpointRounding.AwayFromZero),
            CreatedAt = now,
        });

        docToCommit.AccountId ??= targetAccount.Id;
        docToCommit.Status = DocumentStatuses.Committed;
        docToCommit.CommittedAt = now;
        docToCommit.UpdatedAt = now;

        await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} document {DocumentId} account {AccountId} added {LinesAdded} existing {LinesAlreadyPresent}",
            LogEvents.DocumentCommitted,
            documentId,
            targetAccountId,
            snapshotsSaved,
            0);

        return new ImportResultDto(
            DocumentId: documentId,
            Status: docToCommit.Status,
            LinesAdded: snapshotsSaved,
            LinesAlreadyPresent: 0,
            LinesRemoved: 0,
            ReopenedMonths: []);
    }

    private static async Task<Dictionary<int, IndmoneyLrsRow>> LoadIndmoneyLrsRowsByLineIndexAsync(
        TrueTallyDbContext db,
        int documentId,
        CancellationToken cancellationToken)
    {
        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
            .ConfigureAwait(false);
        if (content is null)
        {
            return [];
        }

        var lrs = IndmoneyLrsParser.ParseWorkbook(content.Content);
        var chronological = lrs.Rows
            .OrderBy(static r => r.TransactionDate)
            .ThenBy(static r => r.RowNumber)
            .ToList();

        var map = new Dictionary<int, IndmoneyLrsRow>(chronological.Count);
        for (var i = 0; i < chronological.Count; i++)
        {
            map[i] = chronological[i];
        }

        return map;
    }

    private static async Task<IReadOnlyList<(DateOnly Date, decimal FxRate)>> LoadUsdInrRateHistoryAsync(
        TrueTallyDbContext db,
        int accountId,
        CancellationToken cancellationToken)
    {
        var postingRates = await (
            from p in db.Postings.AsNoTracking()
            join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
            where e.Posted && p.AccountId == accountId && p.FxRate != null && p.FxRate > 0m
            orderby e.EntryDate descending, e.Id descending
            select new { e.EntryDate, FxRate = p.FxRate!.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (postingRates.Count > 0)
        {
            return postingRates.Select(static x => (x.EntryDate, x.FxRate)).ToList();
        }

        var snapshotRates = await db.ValuationSnapshots
            .AsNoTracking()
            .Where(v => v.AccountId == accountId && v.FxRate != null && v.FxRate > 0m)
            .OrderByDescending(static v => v.AsOf)
            .ThenByDescending(static v => v.Id)
            .Select(static v => new { v.AsOf, FxRate = v.FxRate!.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return snapshotRates.Select(static x => (x.AsOf, x.FxRate)).ToList();
    }

    private static StatementLineDeriveInput ApplyIndmoneyLrsDerivation(
        StatementLineEntity newLine,
        LabelEntity? savedLabel,
        StatementLineDeriveInput defaultInput,
        IndmoneyLrsRow lrsRow)
    {
        var fxRate = lrsRow.ExchangeRate > 0m
            ? lrsRow.ExchangeRate
            : decimal.Round(lrsRow.InrAmount / Math.Abs(lrsRow.UsdAmount), 6, MidpointRounding.AwayFromZero);
        var fxSource = lrsRow.ExchangeRate > 0m ? FxSources.Indmoney : FxSources.Derived;
        var fxDetails = new FxDetails(lrsRow.UsdAmount, "USD", fxRate, fxSource);
        var inrMoney = Money.FromDecimal(lrsRow.InrAmount);

        if (savedLabel is not null && savedLabel.EntryKind != EntryKinds.Unclassified)
        {
            return defaultInput with
            {
                InrOverrideAmount = inrMoney,
                AccountFx = fxDetails,
            };
        }

        return defaultInput with
        {
            EffectiveEntryKind = EntryKinds.Transfer,
            Category = null,
            BucketOverride = null,
            Splits = [],
            InrOverrideAmount = inrMoney,
            AccountFx = fxDetails,
        };
    }

    private static StatementLineDeriveInput ApplyIndmoneyWalletDerivation(
        StatementLineEntity newLine,
        LabelEntity? savedLabel,
        StatementLineDeriveInput defaultInput,
        ClassificationContext classificationContext,
        decimal? explicitUsdInrRate,
        IReadOnlyList<(DateOnly Date, decimal FxRate)> rateHistory)
    {
        decimal fxRate;
        string fxSource;
        if (explicitUsdInrRate is decimal explicitRate && explicitRate > 0m)
        {
            fxRate = explicitRate;
            fxSource = FxSources.Manual;
        }
        else
        {
            var matched = rateHistory.FirstOrDefault(r => r.Date <= newLine.PostingDate);
            if (matched.FxRate <= 0m)
            {
                matched = rateHistory.FirstOrDefault();
            }

            if (matched.FxRate <= 0m)
            {
                throw new DocumentImportProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    "No USD to INR rate is available for wallet fees or dividends yet. Import your INDmoney LRS report first or enter a USD to INR rate.");
            }

            fxRate = matched.FxRate;
            fxSource = FxSources.Derived;
        }

        var signedUsd = newLine.Direction == LineDirections.Credit ? newLine.Amount : -newLine.Amount;
        var inrAmount = Math.Max(0.01m, decimal.Round(newLine.Amount * fxRate, 2, MidpointRounding.AwayFromZero));
        var inrMoney = Money.FromDecimal(inrAmount);
        var fxDetails = new FxDetails(signedUsd, "USD", fxRate, fxSource);

        if (savedLabel is not null && savedLabel.EntryKind != EntryKinds.Unclassified)
        {
            return defaultInput with
            {
                InrOverrideAmount = inrMoney,
                AccountFx = fxDetails,
            };
        }

        var (entryKind, category) = ResolveWalletCashflowTarget(newLine, classificationContext.CategoriesById.Values);
        return defaultInput with
        {
            EffectiveEntryKind = entryKind,
            Category = category is null
                ? null
                : new DerivedCategoryRef(category.Id, category.Kind, category.Name, category.DefaultBucket),
            BucketOverride = null,
            Splits = [],
            InrOverrideAmount = inrMoney,
            AccountFx = fxDetails,
        };
    }

    private static (string EntryKind, CategoryEntity? Category) ResolveWalletCashflowTarget(
        StatementLineEntity line,
        IEnumerable<CategoryEntity> categories)
    {
        var refCode = line.Reference ?? string.Empty;
        if (refCode.Equals("IND-DIVIDEND", StringComparison.OrdinalIgnoreCase))
        {
            var cat = categories.FirstOrDefault(static c => c.Kind == CategoryKinds.Income && c.Name == "Dividends")
                ?? ResolveRoundingIncomeCategory(categories);
            return (EntryKinds.Income, cat);
        }

        if (refCode.Equals("IND-DIVIDEND_TAX", StringComparison.OrdinalIgnoreCase))
        {
            var cat = categories.FirstOrDefault(static c => c.Kind == CategoryKinds.Tax && c.Name == SystemNames.IncomeTaxCategory)
                ?? ResolveRoundingExpenseCategory(categories);
            return (EntryKinds.Spend, cat);
        }

        if (line.Direction == LineDirections.Credit)
        {
            return (EntryKinds.Income, ResolveRoundingIncomeCategory(categories));
        }

        return (EntryKinds.Spend, ResolveRoundingExpenseCategory(categories));
    }

    private static bool IsIndmoneyWalletTradeLine(StagedStatementLineEntity line) =>
        !string.IsNullOrWhiteSpace(line.Reference)
        && line.Reference.StartsWith(IndmoneyWalletParser.TradeChannelMarker + ":", StringComparison.OrdinalIgnoreCase);

    private static async Task InsertLrsFeeEntryIfNeededAsync(
        TrueTallyDbContext writeDb,
        int documentId,
        int targetAccountId,
        string lineKey,
        IndmoneyLrsRow lrsRow,
        ClassificationContext classificationContext,
        HashSet<string> existingRoundingKeys,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var feeTotal = lrsRow.TotalFeeInr;
        if (feeTotal <= 0m)
        {
            return;
        }

        var feeKey = $"{LrsFeeKeyPrefix}{targetAccountId}|{lineKey}";
        if (!existingRoundingKeys.Add(feeKey))
        {
            return;
        }

        var feeCategory = ResolveRoundingExpenseCategory(classificationContext.CategoriesById.Values);
        var feeMoney = Money.FromDecimal(feeTotal);
        var builtFee = EntryBuilder.Create(
                lrsRow.TransactionDate,
                EntryKinds.Spend,
                EntryOrigins.Derived,
                Truncate($"INDmoney LRS GST / bank fee ({lrsRow.TransactionDate:yyyy-MM-dd})", 200))
            .WithSourceDocument(documentId)
            .WithRoundingKey(feeKey)
            .AddAccountPosting(classificationContext.SystemContext.TransfersInTransitAccountId, AccountKinds.Clearing, -feeMoney)
            .AddCategoryPosting(feeCategory.Id, feeCategory.Kind, feeCategory.Name, feeMoney)
            .Build();

        await StatementImportDataOperations
            .InsertPostedDerivedEntryAsync(writeDb, builtFee, now, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<int?> ResolveSurvivingLrsFeeOwnerAsync(
        TrueTallyDbContext db,
        string feeKey,
        CancellationToken cancellationToken)
    {
        var remainder = feeKey[LrsFeeKeyPrefix.Length..];
        var sep = remainder.IndexOf('|');
        if (sep <= 0
            || !int.TryParse(remainder[..sep], NumberStyles.Integer, CultureInfo.InvariantCulture, out var accountId))
        {
            return null;
        }

        var lineKey = remainder[(sep + 1)..];
        return await (
            from sl in db.StatementLines.AsNoTracking()
            join src in db.StatementLineSources.AsNoTracking() on sl.Id equals src.StatementLineId
            where sl.AccountId == accountId && sl.LineKey == lineKey
            orderby src.DocumentId
            select (int?)src.DocumentId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
