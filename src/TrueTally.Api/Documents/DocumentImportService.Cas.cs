using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Importers;

namespace TrueTally.Api.Documents;

public sealed partial class DocumentImportService
{
    public async Task ParseCasDocumentAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new JobFailureException("document_not_found");

        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new JobFailureException("document_content_missing");

        var now = timeProvider.GetUtcNow();
        doc.Status = DocumentStatuses.Parsing;
        doc.RejectCode = null;
        doc.RejectDetail = null;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var pythonPath = await ReadCasparserPythonPathAsync(db, cancellationToken).ConfigureAwait(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();

        string bridgeJson;
        try
        {
            bridgeJson = await casparserRunner
                .ParseCasPdfAsync(content.Content, pythonPath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CasparserException ex)
        {
            await RejectDocumentAsync(db, doc, ex.Code, ex.Message, "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, ex.Message);
        }

        CdslCasStatement cas;
        try
        {
            cas = CdslCasParser.ParseBridgeJson(bridgeJson);
        }
        catch (StatementParseException ex)
        {
            await RejectDocumentAsync(db, doc, ex.Code, ex.FormatRejectDetail(), ex.Location ?? "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, ex.FormatRejectDetail());
        }

        doc.DocType = DocTypes.CdslCas;
        doc.DetectedDocType ??= DocTypes.CdslCas;

        var parsed = CdslCasParser.ToParsedStatement(cas);
        var stageSummary = await StageParsedStatementAsync(db, doc, parsed, now, cancellationToken)
            .ConfigureAwait(false);

        if (stageSummary is null)
        {
            await RejectDocumentAsync(db, doc, "cas_parse_failed", "No holdings found in CDSL CAS.", "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException("cas_parse_failed", "No holdings found in CDSL CAS.");
        }

        logger.Information(
            "Event {EventCode} document {DocumentId} holdings {Holdings} accounts {Accounts} warnings {Warnings} durationMs {DurationMs}",
            LogEvents.DocumentParsed,
            documentId,
            cas.Holdings.Count,
            cas.AccountCount,
            cas.ParseWarningCount,
            sw.ElapsedMilliseconds);
    }

    private async Task<ImportResultDto> CommitCdslCasAsync(
        int documentId,
        int targetAccountId,
        AccountEntity targetAccount,
        CancellationToken cancellationToken)
    {
        byte[] pdfBytes;
        string? pythonPath;
        await using (var readDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var content = await readDb.SourceDocumentContents
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DocumentImportProblemException(404, "not_found", "Document bytes could not be found.");

            pdfBytes = content.Content;
            pythonPath = await ReadCasparserPythonPathAsync(readDb, cancellationToken).ConfigureAwait(false);
        }

        string bridgeJson;
        try
        {
            bridgeJson = await casparserRunner
                .ParseCasPdfAsync(pdfBytes, pythonPath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CasparserException ex)
        {
            throw new DocumentImportProblemException(400, ex.Code, "CDSL CAS parse failed", ex.Message);
        }

        CdslCasStatement cas;
        try
        {
            cas = CdslCasParser.ParseBridgeJson(bridgeJson);
        }
        catch (StatementParseException ex)
        {
            throw new DocumentImportProblemException(400, ex.Code, "CDSL CAS parse failed", ex.FormatRejectDetail());
        }

        await backupService.RunBackupAsync(BackupReasons.PreImport, cancellationToken).ConfigureAwait(false);

        await using var writeDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await writeDb.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var docToCommit = await writeDb.SourceDocuments
            .FirstAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var existingInstruments = await writeDb.Instruments
            .Where(static i => i.Currency == "INR")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byIsin = existingInstruments
            .Where(static i => !string.IsNullOrWhiteSpace(i.Isin))
            .GroupBy(static i => i.Isin!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        var byKindAndName = existingInstruments
            .Where(static i => string.IsNullOrWhiteSpace(i.Isin))
            .GroupBy(
                static i => $"{i.Kind}|{InstrumentNameCleaner.CleanDisplayName(i.Name)}",
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        var existingSnapshots = await writeDb.ValuationSnapshots
            .Where(v => v.AccountId == targetAccountId
                && v.AsOf == cas.PeriodEnd
                && v.Origin == ValuationOrigins.Statement
                && v.InstrumentId != null)
            .ToDictionaryAsync(static v => v.InstrumentId!.Value, cancellationToken)
            .ConfigureAwait(false);

        decimal totalValueInr = 0m;
        var snapshotsSaved = 0;

        foreach (var row in cas.Holdings)
        {
            totalValueInr += row.ValueInr;
            var cleanName = InstrumentNameCleaner.CleanDisplayName(row.Name);
            var effectiveName = Truncate(
                !string.IsNullOrEmpty(cleanName) ? cleanName : row.Name,
                150);

            InstrumentEntity? instrument = null;

            if (row.Isin is not null && byIsin.TryGetValue(row.Isin, out var isinMatch))
            {
                instrument = isinMatch;
            }
            else if (row.Isin is null && byKindAndName.TryGetValue($"{row.Kind}|{effectiveName}", out var nameMatch))
            {
                instrument = nameMatch;
            }

            if (instrument is null)
            {
                instrument = new InstrumentEntity
                {
                    Kind = row.Kind,
                    Symbol = row.Symbol,
                    Isin = row.Isin,
                    Name = effectiveName,
                    Currency = "INR",
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                writeDb.Instruments.Add(instrument);
                await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                if (row.Isin is not null)
                {
                    byIsin[row.Isin] = instrument;
                }
                else
                {
                    byKindAndName[$"{row.Kind}|{effectiveName}"] = instrument;
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(instrument.Symbol) && !string.IsNullOrWhiteSpace(row.Symbol))
                {
                    instrument.Symbol = row.Symbol;
                    instrument.UpdatedAt = now;
                }

                // Heal previously saved noisy CAS corporate-action strings automatically on re-import.
                var existingCleaned = InstrumentNameCleaner.CleanDisplayName(instrument.Name);
                if (!string.IsNullOrEmpty(existingCleaned)
                    && !string.Equals(instrument.Name, existingCleaned, StringComparison.Ordinal)
                    && string.Equals(existingCleaned, effectiveName, StringComparison.OrdinalIgnoreCase))
                {
                    instrument.Name = effectiveName;
                    instrument.UpdatedAt = now;
                }
            }

            var valueInr2 = decimal.Round(row.ValueInr, 2, MidpointRounding.AwayFromZero);

            if (existingSnapshots.TryGetValue(instrument.Id, out var existing))
            {
                existing.Units = row.Units;
                existing.Price = row.Price;
                existing.Value = row.ValueInr;
                existing.Currency = "INR";
                existing.ValueInr = valueInr2;
                existing.FxRate = null;
                existing.FxSource = null;
                existing.CostInr = row.CostInr;
                existing.DocumentId = documentId;
                existing.UpdatedAt = now;
            }
            else
            {
                writeDb.ValuationSnapshots.Add(new ValuationSnapshotEntity
                {
                    AccountId = targetAccountId,
                    InstrumentId = instrument.Id,
                    AsOf = cas.PeriodEnd,
                    Units = row.Units,
                    Price = row.Price,
                    Value = row.ValueInr,
                    Currency = "INR",
                    ValueInr = valueInr2,
                    FxRate = null,
                    FxSource = null,
                    CostInr = row.CostInr,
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
            PeriodStart = cas.PeriodStart,
            PeriodEnd = cas.PeriodEnd,
            OpeningBalance = 0m,
            ClosingBalance = decimal.Round(totalValueInr, 2, MidpointRounding.AwayFromZero),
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

    private static async Task<string?> ReadCasparserPythonPathAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var row = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(static s => s.Key == SettingsEndpoints.CasparserPythonPathKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is null || string.IsNullOrWhiteSpace(row.ValueJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<string?>(row.ValueJson)?.Trim();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
