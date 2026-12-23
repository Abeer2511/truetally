using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Importers;
using TrueTally.Llm;

namespace TrueTally.Api.Documents;

/// <summary>
/// Manages failed AI/importer extractions requiring manual inspection, re-checking, and promotion to staging (D-073).
/// </summary>
public sealed class ExtractionReviewService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public const int MaxExtractedJsonLength = 500_000;

    public async Task<ExtractionReviewDto> CreateOpenReviewAsync(
        int documentId,
        long? llmCallId,
        string extractedJson,
        string failedCheck,
        string failedDetail,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Document not found.");

        var now = timeProvider.GetUtcNow();
        var review = new ExtractionReviewEntity
        {
            DocumentId = documentId,
            LlmCallId = llmCallId,
            ExtractedJson = extractedJson,
            FailedCheck = Truncate(failedCheck, 60),
            FailedDetail = Truncate(failedDetail, 400),
            State = ExtractionReviewStates.Open,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.ExtractionReviews.Add(review);

        doc.Status = DocumentStatuses.Rejected;
        doc.RejectCode = "extraction_review_required";
        doc.RejectDetail = Truncate(failedDetail, 400);
        doc.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.System,
            Action = "extraction_review.create",
            SubjectTable = "extraction_reviews",
            SubjectId = review.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                review.Id,
                review.DocumentId,
                review.State,
                review.FailedCheck,
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Warning(
            "Event {EventCode} review {ReviewId} document {DocumentId} check {Check}",
            LogEvents.ExtractionReviewCreated,
            review.Id,
            documentId,
            review.FailedCheck);

        return await BuildDtoAsync(db, review, doc.DocType, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ExtractionReviewDto>> ListReviewsAsync(
        string? state,
        CancellationToken cancellationToken)
    {
        if (state is not null && !ExtractionReviewStates.All.Contains(state))
        {
            throw new DocumentImportProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Extraction review state must be open, fixed, or discarded.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var query = db.ExtractionReviews.AsNoTracking();
        if (state is not null)
        {
            query = query.Where(r => r.State == state);
        }

        var reviews = await query
            .OrderByDescending(static r => r.CreatedAt)
            .ThenByDescending(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (reviews.Count == 0)
        {
            return [];
        }

        var docIds = reviews.Select(static r => r.DocumentId).Distinct().ToList();
        var docsById = await db.SourceDocuments
            .AsNoTracking()
            .Where(d => docIds.Contains(d.Id))
            .ToDictionaryAsync(static d => d.Id, cancellationToken)
            .ConfigureAwait(false);
        var contentsByDocId = await db.SourceDocumentContents
            .AsNoTracking()
            .Where(c => docIds.Contains(c.SourceDocumentId))
            .ToDictionaryAsync(static c => c.SourceDocumentId, cancellationToken)
            .ConfigureAwait(false);

        var result = new List<ExtractionReviewDto>(reviews.Count);
        foreach (var review in reviews)
        {
            var docType = docsById.TryGetValue(review.DocumentId, out var doc) ? doc.DocType : DocTypes.Unknown;
            var sourcePages = contentsByDocId.TryGetValue(review.DocumentId, out var content)
                ? ExtractSourcePages(content.Content)
                : [];
            result.Add(ToDto(review, docType, sourcePages));
        }

        return result;
    }

    public async Task<ExtractionReviewDto> GetReviewAsync(int reviewId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var review = await db.ExtractionReviews
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Extraction review not found.");

        var doc = await db.SourceDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == review.DocumentId, cancellationToken)
            .ConfigureAwait(false);

        return await BuildDtoAsync(db, review, doc?.DocType ?? DocTypes.Unknown, cancellationToken).ConfigureAwait(false);
    }

    public Task<ExtractionReviewDto> UpdateReviewAsync(
        int reviewId,
        string extractedJson,
        CancellationToken cancellationToken) =>
        UpdateReviewAsync(reviewId, extractedJson, acceptReconciliationGap: false, cancellationToken);

    public async Task<ExtractionReviewDto> UpdateReviewAsync(
        int reviewId,
        string extractedJson,
        bool acceptReconciliationGap,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(extractedJson) || extractedJson.Length > MaxExtractedJsonLength)
        {
            throw new DocumentImportProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Extracted JSON payload must be between 2 and 500,000 characters.");
        }

        string normalizedJson;
        try
        {
            using var parsedDoc = JsonDocument.Parse(extractedJson);
            if (parsedDoc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new DocumentImportProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    "Extracted JSON must be a JSON object.");
            }

            normalizedJson = parsedDoc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            throw new DocumentImportProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Extracted JSON is not valid JSON syntax.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var review = await db.ExtractionReviews
            .FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Extraction review not found.");

        if (review.State != ExtractionReviewStates.Open)
        {
            throw new DocumentImportProblemException(
                409,
                "conflict",
                "Only open extraction reviews can be edited.");
        }

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == review.DocumentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Source document not found.");

        if (acceptReconciliationGap && doc.DocType != DocTypes.IndmoneyHoldings)
        {
            throw new DocumentImportProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Only INDmoney holdings wallet-reconciliation reviews can accept a wallet history gap.");
        }

        var now = timeProvider.GetUtcNow();
        var (passed, failedCheck, failedDetail, stagedStatement) = doc.DocType == DocTypes.IndmoneyHoldings
            ? await ReCheckIndmoneyHoldingsReviewAsync(db, doc, normalizedJson, acceptReconciliationGap, cancellationToken).ConfigureAwait(false)
            : VerifyCardReview(doc.DocType, normalizedJson);

        review.ExtractedJson = normalizedJson;
        review.UpdatedAt = now;

        if (!passed || stagedStatement is null)
        {
            review.FailedCheck = failedCheck is null ? "verification_failed" : Truncate(failedCheck, 60);
            review.FailedDetail = failedDetail is null ? "Checks did not pass." : Truncate(failedDetail, 400);
            doc.RejectCode = "extraction_review_required";
            doc.RejectDetail = review.FailedDetail;
            doc.UpdatedAt = now;

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            return await BuildDtoAsync(db, review, doc.DocType, cancellationToken).ConfigureAwait(false);
        }

        await DocumentImportService
            .StageParsedStatementAsync(db, doc, stagedStatement, now, cancellationToken)
            .ConfigureAwait(false);

        review.State = ExtractionReviewStates.Fixed;
        review.FailedCheck = null;
        review.FailedDetail = null;

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "extraction_review.fix",
            SubjectTable = "extraction_reviews",
            SubjectId = review.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Open }),
            AfterJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Fixed, DocumentId = doc.Id, AcceptedReconciliationGap = acceptReconciliationGap }),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} review {ReviewId} document {DocumentId}",
            LogEvents.ExtractionReviewFixed,
            review.Id,
            doc.Id);

        return await BuildDtoAsync(db, review, doc.DocType, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExtractionReviewDto> DiscardReviewAsync(int reviewId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var review = await db.ExtractionReviews
            .FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Extraction review not found.");

        if (review.State != ExtractionReviewStates.Open)
        {
            throw new DocumentImportProblemException(
                409,
                "conflict",
                "Only open extraction reviews can be discarded.");
        }

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == review.DocumentId, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        review.State = ExtractionReviewStates.Discarded;
        review.UpdatedAt = now;

        if (doc is not null)
        {
            doc.Status = DocumentStatuses.Rejected;
            doc.RejectCode = "extraction_discarded";
            doc.RejectDetail = "Discarded in extraction review";
            doc.UpdatedAt = now;
        }

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "extraction_review.discard",
            SubjectTable = "extraction_reviews",
            SubjectId = review.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Open }),
            AfterJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Discarded, DocumentId = review.DocumentId }),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} review {ReviewId} document {DocumentId}",
            LogEvents.ExtractionReviewDiscarded,
            review.Id,
            review.DocumentId);

        return await BuildDtoAsync(db, review, doc?.DocType ?? DocTypes.Unknown, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ExtractionReviewDto> BuildDtoAsync(
        TrueTallyDbContext db,
        ExtractionReviewEntity review,
        string docType,
        CancellationToken cancellationToken)
    {
        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == review.DocumentId, cancellationToken)
            .ConfigureAwait(false);

        var pages = content is null ? [] : ExtractSourcePages(content.Content);
        return ToDto(review, docType, pages);
    }

    private static ExtractionReviewDto ToDto(
        ExtractionReviewEntity review,
        string docType,
        IReadOnlyList<ExtractionReviewPageTextDto> sourcePages) =>
        new(
            Id: review.Id,
            DocumentId: review.DocumentId,
            DocType: docType,
            LlmCallId: review.LlmCallId,
            State: review.State,
            FailedCheck: review.FailedCheck,
            FailedDetail: review.FailedDetail,
            ExtractedJson: review.ExtractedJson,
            SourcePages: sourcePages,
            CreatedAt: review.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt: review.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));

    internal static IReadOnlyList<ExtractionReviewPageTextDto> ExtractSourcePages(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == (byte)'%' && bytes[1] == (byte)'P' && bytes[2] == (byte)'D' && bytes[3] == (byte)'F')
        {
            try
            {
                var doc = PdfWordReader.Read(bytes, allowEmptyPages: true);
                return PdfVisualTextExtractor.ExtractPages(doc, columnSeparator: " | ")
                    .Select(static p => new ExtractionReviewPageTextDto(p.PageNumber, p.Lines))
                    .ToList();
            }
            catch (PdfWordReadException)
            {
                return [];
            }
        }

        if (bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K')
        {
            return WorkbookPreviewExtractor.ExtractPages(bytes)
                .Select(static s => new ExtractionReviewPageTextDto(s.SheetNumber, s.Lines))
                .ToList();
        }

        return [];
    }

    private static (bool Passed, string? FailedCheck, string? FailedDetail, ParsedStatement? StagedStatement) VerifyCardReview(
        string docType,
        string normalizedJson)
    {
        var verification = ExtractedStatementVerifier.Verify(docType, normalizedJson);
        return (verification.Passed, verification.FailedCheck, verification.FailedDetail, verification.StagedStatement);
    }

    private static async Task<(bool Passed, string? FailedCheck, string? FailedDetail, ParsedStatement? StagedStatement)> ReCheckIndmoneyHoldingsReviewAsync(
        TrueTallyDbContext db,
        SourceDocumentEntity doc,
        string normalizedJson,
        bool acceptReconciliationGap,
        CancellationToken cancellationToken)
    {
        if (!IndmoneyHoldingsParser.TryParseReviewJson(normalizedJson, out var holdings) || holdings is null)
        {
            return (false, "invalid_holdings_json", "Holdings review JSON is missing required fields (asOfDate, rows).", null);
        }

        var rebuiltWallet = acceptReconciliationGap
            ? null
            : await DocumentImportService
                .RebuildCommittedIndmoneyWalletHoldingsAsync(db, doc.SelectedAccountId ?? doc.AccountId, cancellationToken)
                .ConfigureAwait(false);
        var check = IndmoneyHoldingsParser.Verify(holdings, rebuiltWallet);
        if (!check.Passed)
        {
            return (false, check.FailedCheck, check.FailedDetail, null);
        }

        return (true, null, null, IndmoneyHoldingsParser.ToParsedStatement(holdings));
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
