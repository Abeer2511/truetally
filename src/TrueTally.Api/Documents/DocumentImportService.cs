using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Backups;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;
using TrueTally.Importers;
using TrueTally.Llm;

namespace TrueTally.Api.Documents;

public sealed record UploadedFilePayload(string FileName, byte[] Bytes);

public sealed record DuplicateDecisionInput(int LineIndex, string Decision);

public sealed record CommitImportInput(
    int? AccountId,
    int? SectionIndex,
    IReadOnlyList<DuplicateDecisionInput>? DuplicateDecisions,
    decimal? UsdInrRate = null);

public sealed class DocumentImportProblemException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }
    public string Title { get; }
    public string? Check { get; }
    public string? Location { get; }
    public string? Expected { get; }
    public string? Found { get; }

    public DocumentImportProblemException(
        int statusCode,
        string code,
        string title,
        string? detail = null,
        string? check = null,
        string? location = null,
        string? expected = null,
        string? found = null)
        : base(detail ?? title)
    {
        StatusCode = statusCode;
        Code = code;
        Title = title;
        Check = check;
        Location = location;
        Expected = expected;
        Found = found;
    }
}

public sealed partial class DocumentImportService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    IJobStore jobStore,
    BackupService backupService,
    TransferMatchingService transferMatchingService,
    ImportSessionService importSessionService,
    ILlmGateway llmGateway,
    ICasparserRunner casparserRunner,
    ExtractionReviewService extractionReviewService,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    private const int MaxAccountNameSafe = 100;
    private const int MaxRejectDetailLength = 400;

    public Task<IReadOnlyList<UploadResultDto>> UploadDocumentsAsync(
        IReadOnlyList<UploadedFilePayload> files,
        CancellationToken cancellationToken) =>
        UploadDocumentsAsync(files, selectedDocType: null, selectedAccountId: null, cancellationToken);

    public async Task<IReadOnlyList<UploadResultDto>> UploadDocumentsAsync(
        IReadOnlyList<UploadedFilePayload> files,
        string? selectedDocType,
        int? selectedAccountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (selectedDocType is not null && (!DocTypes.All.Contains(selectedDocType) || selectedDocType == DocTypes.Unknown))
        {
            throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "Please select a valid document type or Auto-detect.");
        }

        var results = new List<UploadResultDto>(files.Count);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        if (selectedAccountId is int selAcctId)
        {
            var selectedAccount = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == selAcctId, cancellationToken)
                .ConfigureAwait(false);

            if (selectedAccount is null || selectedAccount.ArchivedAt is not null || selectedAccount.Kind == AccountKinds.Clearing)
            {
                throw new DocumentImportProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    "Selected account could not be found or cannot receive statement imports.");
            }
        }

        foreach (var file in files)
        {
            var safeFileName = Truncate(Path.GetFileName(file.FileName), 260);
            var sha256 = SHA256.HashData(file.Bytes);
            var now = timeProvider.GetUtcNow();

            var existing = await db.SourceDocuments
                .FirstOrDefaultAsync(d => d.Sha256 == sha256, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                if (existing.Status is DocumentStatuses.Undone or DocumentStatuses.Rejected)
                {
                    var reinspection = DocumentTypeDetector.InspectForUpload(safeFileName, file.Bytes);
                    if (reinspection.Outcome == UploadInspectionOutcome.PasswordProtected)
                    {
                        results.Add(new UploadResultDto(safeFileName, "password_protected", null, null));
                        continue;
                    }

                    var detectedType = reinspection.Outcome == UploadInspectionOutcome.Queued
                        ? reinspection.DocType
                        : existing.DetectedDocType ?? existing.DocType;

                    await ResetDocumentForRequeueAsync(
                        db,
                        existing,
                        selectedDocType,
                        detectedType,
                        selectedAccountId,
                        now,
                        cancellationToken).ConfigureAwait(false);

                    var targetJobKind = ResolveIngestionJobKind(existing.DocType);
                    var reparseJob = new JobEntity
                    {
                        Kind = targetJobKind,
                        SubjectId = existing.Id,
                        Status = JobStatuses.Pending,
                        Attempts = 0,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    db.Jobs.Add(reparseJob);
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                    logger.Information(
                        "Event {EventCode} document {DocumentId} docType {DocType} sizeBytes {SizeBytes}",
                        LogEvents.DocumentUploaded,
                        existing.Id,
                        existing.DocType,
                        existing.SizeBytes);

                    results.Add(new UploadResultDto(safeFileName, "queued", existing.Id, reparseJob.Id));
                    continue;
                }

                var existingJobId = await db.Jobs
                    .AsNoTracking()
                    .Where(j => (j.Kind == JobKinds.ParseDocument
                            || j.Kind == JobKinds.LlmExtract
                            || j.Kind == JobKinds.CasParse)
                        && j.SubjectId == existing.Id)
                    .OrderByDescending(static j => j.Id)
                    .Select(static j => (int?)j.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} document {DocumentId}",
                    LogEvents.DocumentDuplicateSkipped,
                    existing.Id);

                results.Add(new UploadResultDto(safeFileName, "duplicate_file", existing.Id, existingJobId));
                continue;
            }

            var inspection = DocumentTypeDetector.InspectForUpload(safeFileName, file.Bytes);
            if (inspection.Outcome == UploadInspectionOutcome.PasswordProtected)
            {
                results.Add(new UploadResultDto(safeFileName, "password_protected", null, null));
                continue;
            }

            if (inspection.Outcome == UploadInspectionOutcome.Unsupported)
            {
                results.Add(new UploadResultDto(safeFileName, "unsupported", null, null));
                continue;
            }

            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var effectiveDocType = selectedDocType ?? inspection.DocType;
            var doc = new SourceDocumentEntity
            {
                Sha256 = sha256,
                DocType = effectiveDocType,
                SelectedDocType = selectedDocType,
                DetectedDocType = inspection.DocType,
                AccountId = null,
                SelectedAccountId = selectedAccountId,
                OriginalFilename = safeFileName,
                SizeBytes = file.Bytes.Length,
                PageCount = inspection.WordDocument is { } wd ? (short)wd.Pages.Count : null,
                Status = DocumentStatuses.Received,
                ReceivedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.SourceDocuments.Add(doc);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.SourceDocumentContents.Add(new SourceDocumentContentEntity
            {
                SourceDocumentId = doc.Id,
                Content = file.Bytes,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            var jobKind = ResolveIngestionJobKind(doc.DocType);
            var jobId = await jobStore.EnqueueAsync(jobKind, doc.Id, now, cancellationToken)
                .ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} document {DocumentId} docType {DocType} sizeBytes {SizeBytes}",
                LogEvents.DocumentUploaded,
                doc.Id,
                doc.DocType,
                doc.SizeBytes);

            results.Add(new UploadResultDto(safeFileName, "queued", doc.Id, jobId));
        }

        var queuedCount = results.Count(static r => r.Outcome == "queued");
        if (queuedCount > 0)
        {
            await importSessionService.RecordUploadInActiveSessionAsync(queuedCount, cancellationToken)
                .ConfigureAwait(false);
        }

        return results;
    }

    public async Task<JobRefDto> RetryDocumentAsync(
        int documentId,
        bool hasDocTypeOverride,
        string? docTypeOverride,
        bool hasAccountIdOverride,
        int? accountIdOverride,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DocumentImportProblemException(404, "not_found", "Document not found");

        if (doc.Status != DocumentStatuses.Rejected)
        {
            throw new DocumentImportProblemException(
                409,
                "conflict",
                "Document is not rejected",
                "Only rejected documents can be retried.");
        }

        if (hasDocTypeOverride && docTypeOverride is not null && (!DocTypes.All.Contains(docTypeOverride) || docTypeOverride == DocTypes.Unknown))
        {
            throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "Please select a valid document type or Auto-detect.");
        }

        if (hasAccountIdOverride && accountIdOverride is int newAcctId)
        {
            var selectedAccount = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == newAcctId, cancellationToken)
                .ConfigureAwait(false);

            if (selectedAccount is null || selectedAccount.ArchivedAt is not null || selectedAccount.Kind == AccountKinds.Clearing)
            {
                throw new DocumentImportProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    "Selected account could not be found or cannot receive statement imports.");
            }
        }

        var detectedType = doc.DetectedDocType;
        if (string.IsNullOrWhiteSpace(detectedType))
        {
            var content = await db.SourceDocumentContents
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
                .ConfigureAwait(false);

            if (content is not null)
            {
                var reinspection = DocumentTypeDetector.InspectForUpload(doc.OriginalFilename, content.Content);
                if (reinspection.Outcome == UploadInspectionOutcome.Queued)
                {
                    detectedType = reinspection.DocType;
                }
            }

            detectedType ??= doc.DocType;
        }

        var nextSelectedDocType = hasDocTypeOverride ? docTypeOverride : doc.SelectedDocType;
        var nextSelectedAccountId = hasAccountIdOverride ? accountIdOverride : doc.SelectedAccountId;

        await ResetDocumentForRequeueAsync(
            db,
            doc,
            nextSelectedDocType,
            detectedType,
            nextSelectedAccountId,
            now,
            cancellationToken).ConfigureAwait(false);

        var jobKind = ResolveIngestionJobKind(doc.DocType);
        var retryJob = new JobEntity
        {
            Kind = jobKind,
            SubjectId = doc.Id,
            Status = JobStatuses.Pending,
            Attempts = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Jobs.Add(retryJob);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} document {DocumentId} job {JobId} docType {DocType}",
            LogEvents.DocumentRetried,
            doc.Id,
            retryJob.Id,
            doc.DocType);

        return new JobRefDto(retryJob.Id);
    }

    private static async Task ResetDocumentForRequeueAsync(
        TrueTallyDbContext db,
        SourceDocumentEntity doc,
        string? selectedDocType,
        string detectedType,
        int? selectedAccountId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var openReviews = await db.ExtractionReviews
            .Where(r => r.DocumentId == doc.Id && r.State == ExtractionReviewStates.Open)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var review in openReviews)
        {
            review.State = ExtractionReviewStates.Discarded;
            review.UpdatedAt = now;
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "extraction_review.discard",
                SubjectTable = "extraction_reviews",
                SubjectId = review.Id.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Open }),
                AfterJson = JsonSerializer.Serialize(new { State = ExtractionReviewStates.Discarded, DocumentId = doc.Id, Reason = "document_retried" }),
                CreatedAt = now,
            });
        }

        var staleSections = await db.StagedStatementSections
            .Where(s => s.DocumentId == doc.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (staleSections.Count > 0)
        {
            db.StagedStatementSections.RemoveRange(staleSections);
        }

        doc.SelectedDocType = selectedDocType;
        doc.DetectedDocType = detectedType;
        doc.DocType = selectedDocType ?? detectedType;
        doc.SelectedAccountId = selectedAccountId;
        doc.AccountId = null;
        doc.Status = DocumentStatuses.Received;
        doc.RejectCode = null;
        doc.RejectDetail = null;
        doc.CommittedAt = null;
        doc.UpdatedAt = now;
    }

    public async Task ParseDocumentAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            throw new JobFailureException("document_not_found");
        }

        doc.Status = DocumentStatuses.Parsing;
        doc.RejectCode = null;
        doc.RejectDetail = null;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (content is null)
        {
            await RejectDocumentAsync(db, doc, "missing_content", "missing_content", "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException("missing_content");
        }

        try
        {
            var indmoneyOutcome = await TryParseIndmoneyDocumentAsync(db, doc, content.Content, now, cancellationToken)
                .ConfigureAwait(false);
            if (indmoneyOutcome.Handled)
            {
                if (indmoneyOutcome.PageCount is int indPages)
                {
                    logger.Information(
                        "Event {EventCode} document {DocumentId} pages {PageCount} sections {SectionCount} lines {LineCount} roundingAdjustments {RoundingAdjustmentCount}",
                        LogEvents.DocumentParsed,
                        doc.Id,
                        indPages,
                        indmoneyOutcome.SectionCount,
                        indmoneyOutcome.LineCount,
                        indmoneyOutcome.RoundingAdjustmentCount);
                }

                return;
            }

            var wordDocument = PdfWordReader.Read(content.Content);
            var detectedType = DocumentTypeDetector.DetectPdfDocType(wordDocument);
            doc.DetectedDocType = detectedType;
            var effectiveType = doc.SelectedDocType
                ?? (doc.DocType != DocTypes.Unknown ? doc.DocType : detectedType);
            doc.DocType = effectiveType;
            ParsedStatement parsed;

            switch (effectiveType)
            {
                case DocTypes.SbiStatement:
                    parsed = SbiStatementParser.Parse(wordDocument);
                    break;
                case DocTypes.AxisStatement:
                    parsed = AxisStatementParser.Parse(wordDocument);
                    break;
                default:
                    await RejectDocumentAsync(db, doc, "unknown_layout", "unknown_layout at document", "document", cancellationToken)
                        .ConfigureAwait(false);
                    throw new JobFailureException("unknown_layout", "unknown_layout at document");
            }

            var stageSummary = await StageParsedStatementAsync(db, doc, parsed, now, cancellationToken)
                .ConfigureAwait(false);

            if (stageSummary is null)
            {
                await RejectDocumentAsync(db, doc, "no_statement_table", "no_statement_table at document", "document", cancellationToken)
                    .ConfigureAwait(false);
                throw new JobFailureException("no_statement_table", "no_statement_table at document");
            }

            logger.Information(
                "Event {EventCode} document {DocumentId} pages {PageCount} sections {SectionCount} lines {LineCount} roundingAdjustments {RoundingAdjustmentCount}",
                LogEvents.DocumentParsed,
                doc.Id,
                parsed.PageCount,
                stageSummary.Value.SectionCount,
                stageSummary.Value.LineCount,
                stageSummary.Value.RoundingAdjustmentCount);
        }
        catch (PdfWordReadException ex)
        {
            var detail = Truncate(ex.Location is null ? ex.Code : $"{ex.Code} at {ex.Location}", MaxRejectDetailLength);
            await RejectDocumentAsync(db, doc, ex.Code, detail, ex.Location ?? "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, detail, ex);
        }
        catch (StatementParseException ex)
        {
            var detail = Truncate(ex.FormatRejectDetail(), MaxRejectDetailLength);
            await RejectDocumentAsync(db, doc, ex.Code, detail, ex.Location ?? "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, detail, ex);
        }
    }

    public async Task<IReadOnlyList<DocumentDto>> ListDocumentsAsync(
        string? status,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var query = db.SourceDocuments.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(d => d.Status == status);
        }

        var docs = await query
            .OrderByDescending(static d => d.Id)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (docs.Count == 0)
        {
            return [];
        }

        var docIds = docs.Select(static d => d.Id).ToList();
        var latestJobs = await db.Jobs
            .AsNoTracking()
            .Where(j => (j.Kind == JobKinds.ParseDocument || j.Kind == JobKinds.LlmExtract)
                && j.SubjectId != null
                && docIds.Contains(j.SubjectId.Value))
            .GroupBy(static j => j.SubjectId!.Value)
            .Select(static g => new { DocId = g.Key, JobId = g.Max(static x => x.Id) })
            .ToDictionaryAsync(static x => x.DocId, static x => (int?)x.JobId, cancellationToken)
            .ConfigureAwait(false);

        var firstSectionsByDocId = (await db.StagedStatementSections
                .AsNoTracking()
                .Where(s => docIds.Contains(s.DocumentId))
                .OrderBy(static s => s.SectionIndex)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .GroupBy(static s => s.DocumentId)
            .ToDictionary(static g => g.Key, static g => g.First());

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        return docs
            .Select(d => ToDocumentDto(
                d,
                latestJobs.GetValueOrDefault(d.Id),
                BuildMismatchWarnings(d, firstSectionsByDocId.GetValueOrDefault(d.Id), accountsById)))
            .ToList();
    }

    public async Task<DocumentDto?> GetDocumentAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var doc = await db.SourceDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            return null;
        }

        var jobId = await db.Jobs
            .AsNoTracking()
            .Where(j => (j.Kind == JobKinds.ParseDocument || j.Kind == JobKinds.LlmExtract)
                && j.SubjectId == documentId)
            .OrderByDescending(static j => j.Id)
            .Select(static j => (int?)j.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var firstSection = await db.StagedStatementSections
            .AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .OrderBy(static s => s.SectionIndex)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        return ToDocumentDto(
            doc,
            jobId,
            BuildMismatchWarnings(doc, firstSection, accountsById));
    }

    public async Task<DocumentParseDiagnosticsDto?> GetDocumentParseDiagnosticsAsync(
        int documentId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var doc = await db.SourceDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            return null;
        }

        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
            .ConfigureAwait(false);

        var latestReview = await db.ExtractionReviews
            .AsNoTracking()
            .Where(r => r.DocumentId == documentId)
            .OrderByDescending(static r => r.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var sourcePages = content is null
            ? []
            : ExtractionReviewService.ExtractSourcePages(content.Content);

        return new DocumentParseDiagnosticsDto(
            DocumentId: doc.Id,
            DocType: doc.DocType,
            Status: doc.Status,
            RejectCode: doc.RejectCode,
            RejectDetail: doc.RejectDetail,
            ExtractionReviewId: latestReview?.Id,
            FailedCheck: latestReview?.FailedCheck,
            FailedDetail: latestReview?.FailedDetail,
            ExtractedJson: latestReview?.ExtractedJson,
            SourcePages: sourcePages);
    }

    public async Task<ImportPreviewDto> GetImportPreviewAsync(
        int documentId,
        int? requestedSectionIndex,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var doc = await db.SourceDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            throw new DocumentImportProblemException(404, "not_found", "Document not found");
        }

        EnsureDocumentPreviewableOrThrow(doc);

        var sections = await db.StagedStatementSections
            .AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .OrderBy(static s => s.SectionIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (sections.Count == 0)
        {
            throw new DocumentImportProblemException(409, "not_parsed", "No statement sections were found in this document.");
        }

        var lineCountsBySection = await db.StagedStatementLines
            .AsNoTracking()
            .Where(l => l.DocumentId == documentId)
            .GroupBy(static l => l.SectionId)
            .Select(static g => new { SectionId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(static x => x.SectionId, static x => x.Count, cancellationToken)
            .ConfigureAwait(false);

        var committedPeriods = await db.StatementPeriods
            .AsNoTracking()
            .Where(sp => sp.DocumentId == documentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var section = requestedSectionIndex is not null
            ? SelectSection(sections, requestedSectionIndex, explicitAccountId: null)
            : SelectDefaultPreviewSection(sections, committedPeriods, lineCountsBySection);

        var stagedLines = await db.StagedStatementLines
            .AsNoTracking()
            .Where(l => l.SectionId == section.Id)
            .OrderBy(static l => l.LineIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var matchedPeriodForSelected = FindCommittedPeriod(section, committedPeriods, sections.Count);
        var selectedHintAccountId = await ResolveActiveNonClearingAccountIdAsync(db, doc.SelectedAccountId, cancellationToken)
            .ConfigureAwait(false);
        var effectiveSectionAccountId = matchedPeriodForSelected?.AccountId ?? section.MatchedAccountId ?? selectedHintAccountId;

        var candidateAccountIds = await FindCandidateAccountIdsAsync(db, section, doc.DocType, cancellationToken)
            .ConfigureAwait(false);

        var newLines = stagedLines.Count;
        var existingLines = 0;
        var possibleDuplicates = new List<PossibleDuplicateDto>();

        if (effectiveSectionAccountId is int matchedAccountId)
        {
            var existingByKey = await db.StatementLines
                .AsNoTracking()
                .Where(l => l.AccountId == matchedAccountId)
                .ToDictionaryAsync(static l => l.LineKey, cancellationToken)
                .ConfigureAwait(false);

            var lineIds = existingByKey.Values.Select(static x => x.Id).ToList();
            var labelMap = await db.Labels
                .AsNoTracking()
                .Where(l => l.AccountId == matchedAccountId && l.Source == LabelSources.Manual)
                .ToDictionaryAsync(static l => l.LineKey, cancellationToken)
                .ConfigureAwait(false);
            var labelIds = labelMap.Values.Select(static l => l.Id).ToList();
            var splitsByLabelId = labelIds.Count == 0
                ? new Dictionary<int, List<LabelSplitEntity>>()
                : (await db.LabelSplits
                        .AsNoTracking()
                        .Where(s => labelIds.Contains(s.LabelId))
                        .OrderBy(static s => s.Id)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                    .GroupBy(static s => s.LabelId)
                    .ToDictionary(static g => g.Key, static g => g.ToList());
            var categoriesById = await db.Categories
                .AsNoTracking()
                .ToDictionaryAsync(static c => c.Id, cancellationToken)
                .ConfigureAwait(false);
            var entryMap = lineIds.Count == 0
                ? new Dictionary<long, EntryEntity>()
                : await db.Entries
                    .AsNoTracking()
                    .Where(e => e.StatementLineId != null && lineIds.Contains(e.StatementLineId.Value))
                    .ToDictionaryAsync(static e => e.StatementLineId!.Value, cancellationToken)
                    .ConfigureAwait(false);
            var sourceFilenames = await LineDtoMapper
                .LoadSourceFilenamesAsync(db, existingByKey.Values, cancellationToken)
                .ConfigureAwait(false);

            newLines = 0;
            foreach (var line in stagedLines)
            {
                var lineKey = LineKey.Compute(
                    matchedAccountId,
                    line.PostingDate,
                    Money.FromDecimal(line.Amount),
                    line.Direction,
                    line.Reference,
                    line.Occurrence);

                if (existingByKey.ContainsKey(lineKey))
                {
                    existingLines++;
                    continue;
                }

                newLines++;

                var minDate = line.PostingDate.AddDays(-1);
                var maxDate = line.PostingDate.AddDays(1);
                var candidates = existingByKey.Values
                    .Where(existing =>
                        existing.Amount == line.Amount
                        && existing.Direction == line.Direction
                        && existing.PostingDate >= minDate
                        && existing.PostingDate <= maxDate
                        && existing.LineKey != lineKey)
                    .Select(existing =>
                    {
                        var existingLabel = labelMap.GetValueOrDefault(existing.LineKey);
                        IReadOnlyList<LabelSplitEntity> existingSplits = existingLabel is not null
                            && splitsByLabelId.TryGetValue(existingLabel.Id, out var splitList)
                                ? splitList
                                : [];
                        return LineDtoMapper.ToLineDto(
                            existing,
                            existingLabel,
                            existingSplits,
                            entryMap.GetValueOrDefault(existing.Id),
                            categoriesById,
                            sourceFilename: sourceFilenames.GetValueOrDefault(existing.FirstDocumentId));
                    })
                    .ToList();

                if (candidates.Count > 0)
                {
                    possibleDuplicates.Add(new PossibleDuplicateDto(
                        LineIndex: line.LineIndex,
                        Line: ToPreviewLineDto(line),
                        Matches: candidates));
                }
            }
        }

        var sectionDtos = sections.Select(s =>
        {
            var matchedPeriod = FindCommittedPeriod(s, committedPeriods, sections.Count);
            return new ImportPreviewSectionDto(
                SectionIndex: s.SectionIndex,
                AccountType: s.AccountType,
                MaskedAccountNumber: s.MaskedAccountNumber,
                AccountId: matchedPeriod?.AccountId ?? s.MatchedAccountId,
                PeriodStart: s.PeriodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                PeriodEnd: s.PeriodEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OpeningBalance: Money.FromDecimal(s.OpeningBalance).ToApiString(),
                ClosingBalance: Money.FromDecimal(s.ClosingBalance).ToApiString(),
                TotalLines: lineCountsBySection.GetValueOrDefault(s.Id),
                Committed: matchedPeriod is not null);
        }).ToList();

        var spannedMonths = MonthCoverageService.EnumerateMonths(section.PeriodStart, section.PeriodEnd).ToList();
        var overlapsClosedMonth = await db.MonthCloses
            .AsNoTracking()
            .Where(m => spannedMonths.Contains(m.YearMonth) && m.State == MonthCloseStates.Closed)
            .OrderBy(static m => m.YearMonth)
            .Select(static m => m.YearMonth)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var roundingAdjustments = ParseRoundingAdjustments(section.RoundingAdjustmentsJson);
        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);
        var mismatchWarnings = BuildMismatchWarnings(doc, section, accountsById);

        return new ImportPreviewDto(
            DocumentId: doc.Id,
            SectionIndex: section.SectionIndex,
            DocType: doc.DocType,
            AccountId: effectiveSectionAccountId,
            CandidateAccountIds: candidateAccountIds,
            PeriodStart: section.PeriodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            PeriodEnd: section.PeriodEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            OpeningBalance: Money.FromDecimal(section.OpeningBalance).ToApiString(),
            ClosingBalance: Money.FromDecimal(section.ClosingBalance).ToApiString(),
            TotalLines: stagedLines.Count,
            NewLines: newLines,
            ExistingLines: existingLines,
            PossibleDuplicates: possibleDuplicates,
            Lines: stagedLines.Select(ToPreviewLineDto).ToList(),
            Checks:
            [
                new ImportCheckDto("running_balance", true),
                new ImportCheckDto("opening_closing", true),
            ],
            RoundingAdjustments: roundingAdjustments.Select(ToRoundingAdjustmentDto).ToList(),
            OverlapsClosedMonth: overlapsClosedMonth,
            MismatchWarnings: mismatchWarnings,
            Committed: matchedPeriodForSelected is not null,
            Sections: sectionDtos);
    }

    public async Task<ImportResultDto> CommitImportAsync(
        int documentId,
        CommitImportInput? input,
        CancellationToken cancellationToken)
    {
        int targetAccountId;
        StagedStatementSectionEntity section;
        IReadOnlyList<StagedStatementLineEntity> stagedLines;
        AccountEntity targetAccount;
        CategoryEntity unclassifiedCategory;
        string docType;
        var skipSet = new HashSet<int>();
        IReadOnlyList<(DateOnly Date, decimal FxRate)> walletRateHistory = [];

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var doc = await db.SourceDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
                .ConfigureAwait(false);

            if (doc is null)
            {
                throw new DocumentImportProblemException(404, "not_found", "Document not found");
            }

            docType = doc.DocType;

            if (doc.Status == DocumentStatuses.Rejected)
            {
                throw CreateRejectedProblem(doc);
            }

            if (doc.Status == DocumentStatuses.Committed && input?.SectionIndex is null)
            {
                throw new DocumentImportProblemException(409, "already_committed", "This document has already been committed.");
            }

            if (doc.Status is not (DocumentStatuses.Parsed or DocumentStatuses.Undone or DocumentStatuses.Committed))
            {
                throw new DocumentImportProblemException(409, "not_parsed", "Document is still parsing. Wait a moment before committing.");
            }

            var sections = await db.StagedStatementSections
                .AsNoTracking()
                .Where(s => s.DocumentId == documentId)
                .OrderBy(static s => s.SectionIndex)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (sections.Count == 0)
            {
                throw new DocumentImportProblemException(409, "not_parsed", "No statement sections were found in this document.");
            }

            section = SelectSection(sections, input?.SectionIndex, input?.AccountId);

            if (input?.AccountId is int explicitId)
            {
                targetAccountId = explicitId;
            }
            else if (section.MatchedAccountId is int matchedId)
            {
                targetAccountId = matchedId;
            }
            else if (doc.SelectedAccountId is int selectedHintId)
            {
                targetAccountId = selectedHintId;
            }
            else
            {
                throw new DocumentImportProblemException(
                    400,
                    "account_not_matched",
                    "Account could not be matched automatically. Select the account from the dropdown and commit again.");
            }

            targetAccount = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == targetAccountId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "The selected account could not be found.");

            if (targetAccount.ArchivedAt is not null || targetAccount.Kind == AccountKinds.Clearing)
            {
                throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "Statements cannot be imported into an archived or clearing account.");
            }

            var periodExists = await db.StatementPeriods
                .AsNoTracking()
                .AnyAsync(sp => sp.DocumentId == documentId && sp.AccountId == targetAccountId, cancellationToken)
                .ConfigureAwait(false);

            if (periodExists)
            {
                throw new DocumentImportProblemException(409, "already_committed", "This account section has already been committed.");
            }

            unclassifiedCategory = await db.Categories
                .AsNoTracking()
                .SingleAsync(static c => c.Name == SystemNames.UnclassifiedCategory && c.Kind == CategoryKinds.Suspense, cancellationToken)
                .ConfigureAwait(false);

            stagedLines = await db.StagedStatementLines
                .AsNoTracking()
                .Where(l => l.SectionId == section.Id)
                .OrderBy(static l => l.LineIndex)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (input?.DuplicateDecisions is { } decisions)
            {
                var validLineIndices = stagedLines.Select(static l => l.LineIndex).ToHashSet();
                foreach (var decision in decisions)
                {
                    if (!validLineIndices.Contains(decision.LineIndex))
                    {
                        throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "One of the duplicate selections is no longer valid. Refresh the preview and try again.");
                    }

                    if (decision.Decision == "skip")
                    {
                        skipSet.Add(decision.LineIndex);
                    }
                    else if (decision.Decision != "keep")
                    {
                        throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "Duplicate selection must be Keep or Skip.");
                    }
                }
            }

            if (docType == DocTypes.IndmoneyWallet)
            {
                walletRateHistory = await LoadUsdInrRateHistoryAsync(db, targetAccountId, cancellationToken)
                    .ConfigureAwait(false);

                var hasCashflowLines = stagedLines.Any(l => !skipSet.Contains(l.LineIndex) && !IsIndmoneyWalletTradeLine(l));
                if (hasCashflowLines
                    && (input?.UsdInrRate is null or <= 0m)
                    && walletRateHistory.Count == 0)
                {
                    throw new DocumentImportProblemException(
                        400,
                        "validation_failed",
                        "Validation failed",
                        "No USD to INR rate is available for wallet fees or dividends yet. Import your INDmoney LRS report first or enter a USD to INR rate.");
                }
            }
        }

        if (docType == DocTypes.IndmoneyHoldings)
        {
            return await CommitIndmoneyHoldingsAsync(
                documentId,
                input,
                targetAccountId,
                targetAccount,
                cancellationToken).ConfigureAwait(false);
        }

        if (docType == DocTypes.CdslCas)
        {
            return await CommitCdslCasAsync(
                documentId,
                targetAccountId,
                targetAccount,
                cancellationToken).ConfigureAwait(false);
        }

        // D-076, architecture §4.3: always take a pre_import backup before writing statement lines or entries.
        await backupService.RunBackupAsync(BackupReasons.PreImport, cancellationToken).ConfigureAwait(false);

        await using var writeDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await writeDb.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var docToCommit = await writeDb.SourceDocuments
            .FirstAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        var lrsRowsByIndex = docToCommit.DocType == DocTypes.IndmoneyLrs
            ? await LoadIndmoneyLrsRowsByLineIndexAsync(writeDb, documentId, cancellationToken).ConfigureAwait(false)
            : [];
        var existingFeeKeys = docToCommit.DocType == DocTypes.IndmoneyLrs
            ? (await writeDb.Entries
                    .AsNoTracking()
                    .Where(e => e.RoundingKey != null && e.RoundingKey.StartsWith(LrsFeeKeyPrefix))
                    .Select(static e => e.RoundingKey!)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal)
            : [];

        var existingLinesMap = await writeDb.StatementLines
            .AsNoTracking()
            .Where(l => l.AccountId == targetAccountId)
            .ToDictionaryAsync(static l => l.LineKey, cancellationToken)
            .ConfigureAwait(false);

        var savedLabelsMap = await writeDb.Labels
            .AsNoTracking()
            .Where(l => l.AccountId == targetAccountId && l.Source == LabelSources.Manual)
            .ToDictionaryAsync(static l => l.LineKey, cancellationToken)
            .ConfigureAwait(false);
        var savedLabelIds = savedLabelsMap.Values.Select(static l => l.Id).ToList();
        var savedSplitsByLabelId = savedLabelIds.Count == 0
            ? new Dictionary<int, List<LabelSplitEntity>>()
            : (await writeDb.LabelSplits
                    .AsNoTracking()
                    .Where(s => savedLabelIds.Contains(s.LabelId))
                    .OrderBy(static s => s.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.LabelId)
                .ToDictionary(static g => g.Key, static g => g.ToList());
        var classificationContext = await EffectiveClassificationResolver
            .LoadContextAsync(writeDb, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var parserName = docToCommit.ParserName ?? SbiStatementParser.ParserName;
        var parserVersion = docToCommit.ParserVersion ?? SbiStatementParser.ParserVersion;

        var linesAdded = 0;
        var linesAlreadyPresent = 0;
        var addedLineMonths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in stagedLines)
        {
            if (skipSet.Contains(line.LineIndex))
            {
                continue;
            }

            if (docToCommit.DocType == DocTypes.IndmoneyWallet && IsIndmoneyWalletTradeLine(line))
            {
                continue;
            }

            var money = Money.FromDecimal(line.Amount);
            var lineKey = LineKey.Compute(
                targetAccountId,
                line.PostingDate,
                money,
                line.Direction,
                line.Reference,
                line.Occurrence);

            if (existingLinesMap.TryGetValue(lineKey, out var existingLine))
            {
                linesAlreadyPresent++;

                var sourceExists = await writeDb.StatementLineSources
                    .AsNoTracking()
                    .AnyAsync(
                        s => s.StatementLineId == existingLine.Id && s.DocumentId == documentId,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!sourceExists)
                {
                    writeDb.StatementLineSources.Add(new StatementLineSourceEntity
                    {
                        StatementLineId = existingLine.Id,
                        DocumentId = documentId,
                        Page = line.Page,
                        RowOnPage = line.RowOnPage,
                        CreatedAt = now,
                    });
                    await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            var newLine = new StatementLineEntity
            {
                AccountId = targetAccountId,
                LineKey = lineKey,
                PostingDate = line.PostingDate,
                ValueDate = line.ValueDate,
                Amount = line.Amount,
                Direction = line.Direction,
                Currency = targetAccount.Currency,
                Reference = line.Reference,
                Occurrence = line.Occurrence,
                Description = line.Description,
                RunningBalance = line.RunningBalance,
                Channel = line.Channel,
                UpiKind = line.UpiKind,
                CounterpartyName = line.CounterpartyName,
                CounterpartyVpa = line.CounterpartyVpa,
                CounterpartyBank = line.CounterpartyBank,
                ParserName = parserName,
                ParserVersion = parserVersion,
                FirstDocumentId = documentId,
                CreatedAt = now,
            };

            writeDb.StatementLines.Add(newLine);
            await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            existingLinesMap[lineKey] = newLine;

            writeDb.StatementLineSources.Add(new StatementLineSourceEntity
            {
                StatementLineId = newLine.Id,
                DocumentId = documentId,
                Page = line.Page,
                RowOnPage = line.RowOnPage,
                CreatedAt = now,
            });
            await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var savedLabel = savedLabelsMap.GetValueOrDefault(lineKey);
            IReadOnlyList<LabelSplitEntity> savedSplits = savedLabel is not null
                && savedSplitsByLabelId.TryGetValue(savedLabel.Id, out var splitList)
                    ? splitList
                    : [];

            var resolved = EffectiveClassificationResolver.Resolve(
                newLine,
                savedLabel,
                savedSplits,
                classificationContext);

            var deriveInput = resolved.DeriveInput;
            IndmoneyLrsRow? matchedLrsRow = null;
            if (docToCommit.DocType == DocTypes.IndmoneyLrs
                && lrsRowsByIndex.TryGetValue(line.LineIndex, out matchedLrsRow))
            {
                deriveInput = ApplyIndmoneyLrsDerivation(newLine, savedLabel, deriveInput, matchedLrsRow);
            }
            else if (docToCommit.DocType == DocTypes.IndmoneyWallet)
            {
                deriveInput = ApplyIndmoneyWalletDerivation(
                    newLine,
                    savedLabel,
                    deriveInput,
                    classificationContext,
                    input?.UsdInrRate,
                    walletRateHistory);
            }

            BuiltEntry builtEntry;
            try
            {
                builtEntry = StatementLineDeriver.Derive(deriveInput);
            }
            catch (InvalidOperationException)
            {
                // Fall back to unclassified if a stale saved label references an archived or incompatible target.
                builtEntry = BasicStatementLineDeriver.BuildUnclassifiedEntry(
                    statementLineId: newLine.Id,
                    accountId: targetAccountId,
                    accountKind: targetAccount.Kind,
                    unclassifiedCategoryId: unclassifiedCategory.Id,
                    postingDate: line.PostingDate,
                    lineAmount: money,
                    direction: line.Direction,
                    lineDescription: line.Description);
            }

            await StatementImportDataOperations
                .InsertPostedDerivedEntryAsync(writeDb, builtEntry, now, cancellationToken)
                .ConfigureAwait(false);

            if (matchedLrsRow is not null)
            {
                await InsertLrsFeeEntryIfNeededAsync(
                    writeDb,
                    documentId,
                    targetAccountId,
                    lineKey,
                    matchedLrsRow,
                    classificationContext,
                    existingFeeKeys,
                    now,
                    cancellationToken).ConfigureAwait(false);
            }

            addedLineMonths.Add(MonthCoverageService.FormatYearMonth(line.PostingDate));
            linesAdded++;
        }

        var stagedAdjustments = ParseRoundingAdjustments(section.RoundingAdjustmentsJson);
        if (stagedAdjustments.Count > 0)
        {
            var stagedLinesByIndex = stagedLines.ToDictionary(static l => l.LineIndex);
            var existingKeys = (await writeDb.Entries
                    .AsNoTracking()
                    .Where(e => e.RoundingKey != null)
                    .Select(static e => e.RoundingKey!)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var adjustment in stagedAdjustments)
            {
                var roundingKey = ComputeRoundingKey(
                    targetAccountId,
                    section.PeriodEnd,
                    adjustment,
                    stagedLinesByIndex);

                if (!existingKeys.Add(roundingKey))
                {
                    continue;
                }

                var accountDelta = Money.FromDecimal(adjustment.AccountDelta);
                var isCreditToAccount = accountDelta.IsPositive;
                var category = isCreditToAccount
                    ? ResolveRoundingIncomeCategory(classificationContext.CategoriesById.Values)
                    : ResolveRoundingExpenseCategory(classificationContext.CategoriesById.Values);

                var builtAdjustment = EntryBuilder.Create(
                        adjustment.PostingDate,
                        isCreditToAccount ? EntryKinds.Income : EntryKinds.Spend,
                        EntryOrigins.Derived,
                        Truncate($"Bank statement rounding adjustment ({adjustment.Location})", 200))
                    .WithSourceDocument(documentId)
                    .WithRoundingKey(roundingKey)
                    .AddAccountPosting(targetAccountId, targetAccount.Kind, accountDelta)
                    .AddCategoryPosting(category.Id, category.Kind, category.Name, -accountDelta)
                    .Build();

                await StatementImportDataOperations
                    .InsertPostedDerivedEntryAsync(writeDb, builtAdjustment, now, cancellationToken)
                    .ConfigureAwait(false);

                addedLineMonths.Add(MonthCoverageService.FormatYearMonth(adjustment.PostingDate));
            }
        }

        writeDb.StatementPeriods.Add(new StatementPeriodEntity
        {
            AccountId = targetAccountId,
            DocumentId = documentId,
            PeriodStart = section.PeriodStart,
            PeriodEnd = section.PeriodEnd,
            OpeningBalance = section.OpeningBalance,
            ClosingBalance = section.ClosingBalance,
            CreatedAt = now,
        });

        docToCommit.AccountId ??= targetAccountId;
        docToCommit.Status = DocumentStatuses.Committed;
        docToCommit.CommittedAt = now;
        docToCommit.UpdatedAt = now;

        var reopenedMonths = new List<string>();
        if (addedLineMonths.Count > 0)
        {
            var closedRows = await writeDb.MonthCloses
                .Where(m => addedLineMonths.Contains(m.YearMonth) && m.State == MonthCloseStates.Closed)
                .OrderBy(static m => m.YearMonth)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var closed in closedRows)
            {
                closed.State = MonthCloseStates.ChangedAfterClose;
                closed.ReopenedAt = now;
                reopenedMonths.Add(closed.YearMonth);

                writeDb.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.System,
                    Action = "month.reopen",
                    SubjectTable = "month_closes",
                    SubjectId = closed.YearMonth,
                    BeforeJson = System.Text.Json.JsonSerializer.Serialize(new { State = MonthCloseStates.Closed }),
                    AfterJson = System.Text.Json.JsonSerializer.Serialize(new { State = MonthCloseStates.ChangedAfterClose, DocumentId = documentId }),
                    CreatedAt = now,
                });
            }
        }

        await writeDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        foreach (var reopenedMonth in reopenedMonths)
        {
            logger.Warning("Event {EventCode} month {YearMonth} document {DocumentId}", LogEvents.MonthReopened, reopenedMonth, documentId);
        }

        await transferMatchingService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} document {DocumentId} account {AccountId} added {LinesAdded} existing {LinesAlreadyPresent}",
            LogEvents.DocumentCommitted,
            documentId,
            targetAccountId,
            linesAdded,
            linesAlreadyPresent);

        return new ImportResultDto(
            DocumentId: documentId,
            Status: docToCommit.Status,
            LinesAdded: linesAdded,
            LinesAlreadyPresent: linesAlreadyPresent,
            LinesRemoved: 0,
            ReopenedMonths: reopenedMonths);
    }

    public async Task<ImportResultDto> UndoImportAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            throw new DocumentImportProblemException(404, "not_found", "Document not found");
        }

        if (doc.Status != DocumentStatuses.Committed)
        {
            throw new DocumentImportProblemException(409, "conflict", "Only committed documents can be undone");
        }

        var sources = await db.StatementLineSources
            .Where(s => s.DocumentId == documentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var affectedLineIds = sources.Select(static s => s.StatementLineId).Distinct().ToList();
        if (sources.Count > 0)
        {
            db.StatementLineSources.RemoveRange(sources);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var periods = await db.StatementPeriods
            .Where(p => p.DocumentId == documentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (periods.Count > 0)
        {
            db.StatementPeriods.RemoveRange(periods);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var linesRemoved = 0;
        if (affectedLineIds.Count > 0)
        {
            var remainingLineIds = (await db.StatementLineSources
                .AsNoTracking()
                .Where(s => affectedLineIds.Contains(s.StatementLineId))
                .Select(static s => s.StatementLineId)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToHashSet();

            var orphanedLineIds = affectedLineIds.Where(id => !remainingLineIds.Contains(id)).ToList();

            if (orphanedLineIds.Count > 0)
            {
                var derivedEntries = await db.Entries
                    .Where(e => e.StatementLineId != null && orphanedLineIds.Contains(e.StatementLineId.Value))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var entry in derivedEntries)
                {
                    await StatementImportDataOperations
                        .DeleteDerivedEntryWithContextAsync(db, entry, cancellationToken)
                        .ConfigureAwait(false);
                }

                var orphanedLines = await db.StatementLines
                    .Where(l => orphanedLineIds.Contains(l.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                db.StatementLines.RemoveRange(orphanedLines);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                linesRemoved = orphanedLines.Count;
            }
        }

        var now = timeProvider.GetUtcNow();
        var docRoundingEntries = await db.Entries
            .Where(e => e.DocumentId == documentId && e.RoundingKey != null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (docRoundingEntries.Count > 0)
        {
            var survivingOwners = await ResolveSurvivingRoundingKeyOwnersAsync(db, cancellationToken)
                .ConfigureAwait(false);

            foreach (var entry in docRoundingEntries)
            {
                if (entry.RoundingKey is not null
                    && survivingOwners.TryGetValue(entry.RoundingKey, out var survivingDocId))
                {
                    entry.DocumentId = survivingDocId;
                    entry.UpdatedAt = now;
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (entry.RoundingKey is not null
                    && entry.RoundingKey.StartsWith(LrsFeeKeyPrefix, StringComparison.Ordinal))
                {
                    var survivingLrsDocId = await ResolveSurvivingLrsFeeOwnerAsync(db, entry.RoundingKey, cancellationToken)
                        .ConfigureAwait(false);
                    if (survivingLrsDocId is int ownerDocId)
                    {
                        entry.DocumentId = ownerDocId;
                        entry.UpdatedAt = now;
                        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                }

                await StatementImportDataOperations
                    .DeleteDerivedEntryWithContextAsync(db, entry, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await db.ValuationSnapshots
            .Where(v => v.DocumentId == documentId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        doc.Status = DocumentStatuses.Undone;
        doc.CommittedAt = null;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        await transferMatchingService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} document {DocumentId} removed {LinesRemoved}",
            LogEvents.DocumentUndone,
            documentId,
            linesRemoved);

        return new ImportResultDto(
            DocumentId: documentId,
            Status: doc.Status,
            LinesAdded: 0,
            LinesAlreadyPresent: 0,
            LinesRemoved: linesRemoved,
            ReopenedMonths: []);
    }

    public async Task<ResetImportsResultDto> ResetImportsAsync(CancellationToken cancellationToken)
    {
        await using (var checkDb = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var hasActiveJobs = await checkDb.Jobs
                .AsNoTracking()
                .AnyAsync(
                    j => j.Kind != JobKinds.Backup
                        && (j.Status == JobStatuses.Pending || j.Status == JobStatuses.Running),
                    cancellationToken)
                .ConfigureAwait(false);

            if (hasActiveJobs)
            {
                throw new DocumentImportProblemException(
                    409,
                    "conflict",
                    "Background jobs active",
                    "Wait for pending or running import jobs to finish before resetting.");
            }
        }

        // Take a verified encrypted backup before wiping imported statements, lines, and reviews.
        var backup = await backupService.RunBackupAsync(BackupReasons.PreImport, cancellationToken)
            .ConfigureAwait(false);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var derivedEntries = await db.Entries
            .Where(static e => e.Origin == EntryOrigins.Derived)
            .OrderByDescending(static e => e.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (derivedEntries.Count > 0)
        {
            var derivedIds = derivedEntries.Select(static e => e.Id).ToHashSet();
            var referencingEntries = await db.Entries
                .Where(e => e.ReversesEntryId != null && derivedIds.Contains(e.ReversesEntryId.Value))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (referencingEntries.Count > 0)
            {
                foreach (var rev in referencingEntries)
                {
                    rev.ReversesEntryId = null;
                }
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach (var entry in derivedEntries)
            {
                await StatementImportDataOperations
                    .DeleteDerivedEntryWithContextAsync(db, entry, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await db.StatementLineSources.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var linesDeleted = await db.StatementLines.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.StatementPeriods.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.StagedStatementLines.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.StagedStatementSections.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.ExtractionReviews.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.ValuationSnapshots
            .Where(static v => v.DocumentId != null)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
        await db.LlmCalls
            .Where(static c => c.DocumentId != null)
            .ExecuteUpdateAsync(
                static setters => setters.SetProperty(static c => c.DocumentId, static _ => (int?)null),
                cancellationToken)
            .ConfigureAwait(false);
        await db.SourceDocumentContents.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var documentsDeleted = await db.SourceDocuments.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.LabelSplits.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var labelsDeleted = await db.Labels.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var transferLinksDeleted = await db.TransferLinks.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var monthClosesDeleted = await db.MonthCloses.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.CoverageExemptions.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var importSessionsDeleted = await db.ImportSessions.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var jobsDeleted = await db.Jobs
            .Where(static j => j.Kind != JobKinds.Backup)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        var manualEntriesDeleted = await AccountLedgerOperations
            .DeleteAllManualEntriesForResetAsync(db, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var accountsOpeningReset = await db.Accounts
            .Where(static a => a.OpeningBalance != 0m)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static a => a.OpeningBalance, static _ => 0m)
                    .SetProperty(static a => a.UpdatedAt, _ => now),
                cancellationToken)
            .ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = LogEvents.ImportsReset,
            SubjectTable = "source_documents",
            SubjectId = "all",
            BeforeJson = null,
            AfterJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                backupRunId = backup.BackupRunId,
                documentsDeleted,
                linesDeleted,
                entriesDeleted = derivedEntries.Count,
                manualEntriesDeleted,
                accountsOpeningReset,
                labelsDeleted,
                transferLinksDeleted,
                monthClosesDeleted,
                importSessionsDeleted,
                jobsDeleted,
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Warning(
            "Event {EventCode} backup {BackupRunId} documents {Documents} lines {Lines} entries {Entries} manualEntries {ManualEntries} accountsOpeningReset {AccountsOpeningReset}",
            LogEvents.ImportsReset,
            backup.BackupRunId,
            documentsDeleted,
            linesDeleted,
            derivedEntries.Count,
            manualEntriesDeleted,
            accountsOpeningReset);

        return new ResetImportsResultDto(
            BackupRunId: backup.BackupRunId,
            DocumentsDeleted: documentsDeleted,
            LinesDeleted: linesDeleted,
            EntriesDeleted: derivedEntries.Count,
            ManualEntriesDeleted: manualEntriesDeleted,
            AccountsOpeningReset: accountsOpeningReset,
            LabelsDeleted: labelsDeleted,
            TransferLinksDeleted: transferLinksDeleted,
            MonthClosesDeleted: monthClosesDeleted,
            ImportSessionsDeleted: importSessionsDeleted,
            JobsDeleted: jobsDeleted);
    }

    private async Task RejectDocumentAsync(
        TrueTallyDbContext db,
        SourceDocumentEntity doc,
        string rejectCode,
        string rejectDetail,
        string location,
        CancellationToken cancellationToken)
    {
        var oldSections = await db.StagedStatementSections
            .Where(s => s.DocumentId == doc.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (oldSections.Count > 0)
        {
            db.StagedStatementSections.RemoveRange(oldSections);
        }

        doc.Status = DocumentStatuses.Rejected;
        doc.RejectCode = Truncate(rejectCode, 60);
        doc.RejectDetail = Truncate(rejectDetail, MaxRejectDetailLength);
        doc.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        logger.Warning(
            "Event {EventCode} document {DocumentId} code {RejectCode} location {Location}",
            LogEvents.DocumentRejected,
            doc.Id,
            doc.RejectCode,
            location);
    }

    private static void EnsureDocumentPreviewableOrThrow(SourceDocumentEntity doc)
    {
        if (doc.Status == DocumentStatuses.Rejected)
        {
            throw CreateRejectedProblem(doc);
        }

        if (doc.Status is not (DocumentStatuses.Parsed or DocumentStatuses.Undone or DocumentStatuses.Committed))
        {
            throw new DocumentImportProblemException(409, "not_parsed", "Document is still parsing. Wait a moment for it to finish.");
        }
    }

    private static DocumentImportProblemException CreateRejectedProblem(SourceDocumentEntity doc)
    {
        var detail = doc.RejectDetail ?? doc.RejectCode ?? "Document validation failed";
        string? check = null;
        string? location = null;
        string? expected = null;
        string? found = null;

        var match = RejectDetailRegex().Match(detail);
        if (match.Success)
        {
            check = match.Groups["check"].Value;
            location = match.Groups["location"].Value;
            expected = match.Groups["expected"].Success ? match.Groups["expected"].Value : null;
            found = match.Groups["found"].Success ? match.Groups["found"].Value : null;
        }

        return new DocumentImportProblemException(
            statusCode: 409,
            code: doc.RejectCode ?? "rejected",
            title: "Document rejected",
            detail: detail,
            check: check,
            location: location,
            expected: expected,
            found: found);
    }

    private static StagedStatementSectionEntity SelectDefaultPreviewSection(
        IReadOnlyList<StagedStatementSectionEntity> sections,
        IReadOnlyList<StatementPeriodEntity> committedPeriods,
        IReadOnlyDictionary<int, int> lineCountsBySection)
    {
        if (committedPeriods.Count > 0 && sections.Count > 1)
        {
            var uncommittedWithLines = sections
                .Where(s => FindCommittedPeriod(s, committedPeriods, sections.Count) is null
                    && lineCountsBySection.GetValueOrDefault(s.Id) > 0)
                .ToList();

            if (uncommittedWithLines.Count > 0)
            {
                return SelectSection(uncommittedWithLines, requestedSectionIndex: null, explicitAccountId: null);
            }
        }

        return SelectSection(sections, requestedSectionIndex: null, explicitAccountId: null);
    }

    private static StatementPeriodEntity? FindCommittedPeriod(
        StagedStatementSectionEntity section,
        IReadOnlyList<StatementPeriodEntity> committedPeriods,
        int totalSections)
    {
        if (committedPeriods.Count == 0)
        {
            return null;
        }

        if (section.MatchedAccountId is int matchedAccountId)
        {
            var byAccount = committedPeriods.FirstOrDefault(p => p.AccountId == matchedAccountId);
            if (byAccount is not null)
            {
                return byAccount;
            }
        }

        var byPeriod = committedPeriods.FirstOrDefault(p =>
            p.PeriodStart == section.PeriodStart
            && p.PeriodEnd == section.PeriodEnd
            && p.OpeningBalance == section.OpeningBalance
            && p.ClosingBalance == section.ClosingBalance);
        if (byPeriod is not null)
        {
            return byPeriod;
        }

        return totalSections == 1 ? committedPeriods[0] : null;
    }

    private static StagedStatementSectionEntity SelectSection(
        IReadOnlyList<StagedStatementSectionEntity> sections,
        int? requestedSectionIndex,
        int? explicitAccountId)
    {
        if (requestedSectionIndex is int idx)
        {
            return sections.FirstOrDefault(s => s.SectionIndex == idx)
                ?? throw new DocumentImportProblemException(400, "validation_failed", "Validation failed", "The selected statement section was not found in this document.");
        }

        if (explicitAccountId is int reqAcctId)
        {
            var matched = sections.FirstOrDefault(s => s.MatchedAccountId == reqAcctId);
            if (matched is not null)
            {
                return matched;
            }
        }

        return sections.FirstOrDefault(static s => s.MatchedAccountId is not null && !s.IsLiability)
            ?? sections.FirstOrDefault(static s => s.MatchedAccountId is not null)
            ?? sections.FirstOrDefault(static s => !s.IsLiability)
            ?? sections[0];
    }

    private static async Task<IReadOnlyList<int>> FindCandidateAccountIdsAsync(
        TrueTallyDbContext db,
        StagedStatementSectionEntity section,
        string docType,
        CancellationToken cancellationToken)
    {
        var isIndmoney = docType is DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings;
        var accounts = await db.Accounts
            .AsNoTracking()
            .Where(a => a.ArchivedAt == null
                && a.Kind != AccountKinds.Clearing
                && (isIndmoney ? a.Currency == "USD" || a.Kind == AccountKinds.UsBroker : a.Currency == "INR"))
            .OrderBy(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var (preferredKind, preferredInstitutions) = ResolveExpectedAccountTargets(docType, section);
        var exactCandidates = accounts
            .Where(a => preferredInstitutions.Contains(a.Institution) && a.Kind == preferredKind)
            .Select(static a => a.Id)
            .ToList();

        if (exactCandidates.Count > 0)
        {
            return exactCandidates;
        }

        var kindCandidates = accounts
            .Where(a => a.Kind == preferredKind)
            .Select(static a => a.Id)
            .ToList();

        if (kindCandidates.Count > 0)
        {
            return kindCandidates;
        }

        var instCandidates = accounts
            .Where(a => preferredInstitutions.Contains(a.Institution))
            .Select(static a => a.Id)
            .ToList();

        return instCandidates.Count > 0 ? instCandidates : accounts.Select(static a => a.Id).ToList();
    }

    private static string ResolveIngestionJobKind(string docType) =>
        docType switch
        {
            DocTypes.CdslCas => JobKinds.CasParse,
            DocTypes.AxisCard
                or DocTypes.SbiCard
                or DocTypes.IciciCard
                or DocTypes.Payslip
                or DocTypes.Form16
                or DocTypes.EpfPassbook
                or DocTypes.PpfStatement => JobKinds.LlmExtract,
            _ => JobKinds.ParseDocument,
        };

    private static (string Kind, IReadOnlyList<string> InstitutionsList) ResolveExpectedAccountTargets(
        string docType,
        StagedStatementSectionEntity section)
    {
        if (docType == DocTypes.AxisCard)
        {
            return (AccountKinds.CreditCard, [Institutions.Axis]);
        }

        if (docType == DocTypes.SbiCard)
        {
            return (AccountKinds.CreditCard, [Institutions.SbiCard, Institutions.Sbi]);
        }

        if (docType == DocTypes.IciciCard)
        {
            return (AccountKinds.CreditCard, [Institutions.Icici]);
        }

        if (docType is DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings)
        {
            return (AccountKinds.UsBroker, [Institutions.Indmoney]);
        }

        if (docType == DocTypes.CdslCas)
        {
            return (AccountKinds.Investment, [Institutions.Cdsl]);
        }

        if (docType == DocTypes.AxisStatement)
        {
            return (section.IsLiability ? AccountKinds.Loan : AccountKinds.Savings, [Institutions.Axis]);
        }

        if (section.AccountType.Contains("CARD", StringComparison.OrdinalIgnoreCase))
        {
            return (AccountKinds.CreditCard, [Institutions.Axis, Institutions.SbiCard, Institutions.Icici]);
        }

        return (section.IsLiability ? AccountKinds.Loan : AccountKinds.Savings, [Institutions.Sbi]);
    }

    private static DocumentDto ToDocumentDto(
        SourceDocumentEntity d,
        int? latestJobId,
        IReadOnlyList<string> mismatchWarnings) =>
        new(
            Id: d.Id,
            DocType: d.DocType,
            SelectedDocType: d.SelectedDocType,
            DetectedDocType: d.DetectedDocType,
            AccountId: d.AccountId,
            SelectedAccountId: d.SelectedAccountId,
            OriginalFilename: d.OriginalFilename,
            PageCount: d.PageCount,
            Status: d.Status,
            RejectCode: d.RejectCode,
            RejectDetail: d.RejectDetail,
            ParserName: d.ParserName,
            ParserVersion: d.ParserVersion,
            MismatchWarnings: mismatchWarnings,
            ReceivedAt: d.ReceivedAt.ToString("O", CultureInfo.InvariantCulture),
            CommittedAt: d.CommittedAt?.ToString("O", CultureInfo.InvariantCulture),
            JobId: latestJobId);

    private static async Task<int?> ResolveActiveNonClearingAccountIdAsync(
        TrueTallyDbContext db,
        int? accountId,
        CancellationToken cancellationToken)
    {
        if (accountId is not int id)
        {
            return null;
        }

        var exists = await db.Accounts
            .AsNoTracking()
            .AnyAsync(a => a.Id == id && a.ArchivedAt == null && a.Kind != AccountKinds.Clearing, cancellationToken)
            .ConfigureAwait(false);

        return exists ? id : null;
    }

    private static IReadOnlyList<string> BuildMismatchWarnings(
        SourceDocumentEntity doc,
        StagedStatementSectionEntity? section,
        IReadOnlyDictionary<int, AccountEntity> accountsById)
    {
        var warnings = new List<string>();

        if (!string.IsNullOrWhiteSpace(doc.SelectedDocType)
            && !string.IsNullOrWhiteSpace(doc.DetectedDocType)
            && doc.DetectedDocType != DocTypes.Unknown
            && !string.Equals(doc.SelectedDocType, doc.DetectedDocType, StringComparison.Ordinal))
        {
            warnings.Add(
                $"You chose \"{FormatDocTypeLabel(doc.SelectedDocType)}\", but this file looks like \"{FormatDocTypeLabel(doc.DetectedDocType)}\".");
        }

        if (doc.SelectedAccountId is int selectedId && accountsById.TryGetValue(selectedId, out var selectedAccount))
        {
            var expectedType = !string.IsNullOrWhiteSpace(doc.DetectedDocType) && doc.DetectedDocType != DocTypes.Unknown
                ? doc.DetectedDocType
                : doc.DocType;

            if (expectedType != DocTypes.Unknown)
            {
                var (expectedKind, expectedInstitutions) = ResolveExpectedAccountTargetsForType(expectedType, section);
                var kindOk = expectedKind switch
                {
                    AccountKinds.CreditCard => selectedAccount.Kind == AccountKinds.CreditCard,
                    AccountKinds.UsBroker => selectedAccount.Kind is AccountKinds.UsBroker or AccountKinds.Investment,
                    _ => selectedAccount.Kind is AccountKinds.Savings or AccountKinds.Loan or AccountKinds.Rd or AccountKinds.Fd,
                };
                var institutionOk = expectedInstitutions.Count == 0 || expectedInstitutions.Contains(selectedAccount.Institution);

                if (!kindOk || !institutionOk)
                {
                    warnings.Add(
                        $"You chose \"{selectedAccount.Name}\" ({selectedAccount.Institution} / {selectedAccount.Kind}), which does not match this {FormatDocTypeLabel(expectedType)} statement.");
                }
            }

            if (section is not null)
            {
                var trailingDigits = ExtractedStatementVerifier.ExtractTrailingDigits(section.MaskedAccountNumber)
                    ?? section.MaskedLast4;

                if (!string.IsNullOrWhiteSpace(trailingDigits)
                    && !string.IsNullOrWhiteSpace(selectedAccount.MaskedIdentifier)
                    && !selectedAccount.MaskedIdentifier.EndsWith(trailingDigits, StringComparison.Ordinal))
                {
                    warnings.Add(
                        $"You chose \"{selectedAccount.Name}\" (••{selectedAccount.MaskedIdentifier}), but the statement shows digits ending in {trailingDigits}.");
                }
                else if (section.MatchedAccountId is int matchedId
                    && matchedId != selectedId
                    && accountsById.TryGetValue(matchedId, out var matchedAccount))
                {
                    warnings.Add(
                        $"You chose \"{selectedAccount.Name}\", but the statement matched \"{matchedAccount.Name}\".");
                }
            }
        }

        return warnings;
    }

    private static (string Kind, IReadOnlyList<string> InstitutionsList) ResolveExpectedAccountTargetsForType(
        string docType,
        StagedStatementSectionEntity? section)
    {
        if (section is not null)
        {
            return ResolveExpectedAccountTargets(docType, section);
        }

        return docType switch
        {
            DocTypes.AxisCard => (AccountKinds.CreditCard, [Institutions.Axis]),
            DocTypes.SbiCard => (AccountKinds.CreditCard, [Institutions.SbiCard, Institutions.Sbi]),
            DocTypes.IciciCard => (AccountKinds.CreditCard, [Institutions.Icici]),
            DocTypes.AxisStatement => (AccountKinds.Savings, [Institutions.Axis]),
            DocTypes.SbiStatement => (AccountKinds.Savings, [Institutions.Sbi]),
            DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings => (AccountKinds.UsBroker, [Institutions.Indmoney]),
            _ => (AccountKinds.Savings, []),
        };
    }

    private static string FormatDocTypeLabel(string docType) =>
        docType switch
        {
            DocTypes.SbiStatement => "SBI Bank statement",
            DocTypes.AxisStatement => "Axis Bank statement",
            DocTypes.AxisCard => "Axis Credit Card",
            DocTypes.SbiCard => "SBI Card",
            DocTypes.IciciCard => "ICICI Credit Card",
            DocTypes.CdslCas => "CDSL CAS",
            DocTypes.Payslip => "Payslip",
            DocTypes.Form16 => "Form 16",
            DocTypes.EpfPassbook => "EPF passbook",
            DocTypes.PpfStatement => "PPF statement",
            DocTypes.IndmoneyLrs => "INDmoney LRS",
            DocTypes.IndmoneyWallet => "INDmoney wallet",
            DocTypes.IndmoneyHoldings => "INDmoney holdings",
            _ => docType,
        };

    private static PreviewLineDto ToPreviewLineDto(StagedStatementLineEntity line) =>
        new(
            PostingDate: line.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Amount: Money.FromDecimal(line.Amount).ToApiString(),
            Direction: line.Direction,
            Reference: line.Reference,
            Description: line.Description,
            RunningBalance: line.RunningBalance is decimal rb ? Money.FromDecimal(rb).ToApiString() : null,
            Page: line.Page,
            RowOnPage: line.RowOnPage);

    private static string? SerializeRoundingAdjustments(IReadOnlyList<StatementRoundingAdjustment> adjustments)
    {
        if (adjustments.Count == 0)
        {
            return null;
        }

        var records = adjustments.Select(static a => new StagedRoundingAdjustmentRecord(
            a.Check,
            a.Location,
            a.PostingDate,
            a.LineIndex,
            a.ExpectedBalance.Amount,
            a.FoundBalance.Amount,
            a.AccountDelta.Amount)).ToList();

        return JsonSerializer.Serialize(records);
    }

    private static IReadOnlyList<StagedRoundingAdjustmentRecord> ParseRoundingAdjustments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<StagedRoundingAdjustmentRecord>>(json) ?? [];
    }

    private static RoundingAdjustmentDto ToRoundingAdjustmentDto(StagedRoundingAdjustmentRecord record) =>
        new(
            Check: record.Check,
            Location: record.Location,
            PostingDate: record.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ExpectedBalance: Money.FromDecimal(record.ExpectedBalance).ToApiString(),
            FoundBalance: Money.FromDecimal(record.FoundBalance).ToApiString(),
            AccountDelta: Money.FromDecimal(record.AccountDelta).ToApiString());

    private static string ComputeRoundingKey(
        int accountId,
        DateOnly periodEnd,
        StagedRoundingAdjustmentRecord adjustment,
        IReadOnlyDictionary<int, StagedStatementLineEntity> linesByIndex)
    {
        if (adjustment.LineIndex is int lineIndex && linesByIndex.TryGetValue(lineIndex, out var line))
        {
            var lineKey = LineKey.Compute(
                accountId,
                line.PostingDate,
                Money.FromDecimal(line.Amount),
                line.Direction,
                line.Reference,
                line.Occurrence);
            return $"rb|{accountId}|{lineKey}";
        }

        return $"oc|{accountId}|{periodEnd:yyyy-MM-dd}";
    }

    private static CategoryEntity ResolveRoundingIncomeCategory(IEnumerable<CategoryEntity> categories) =>
        categories.FirstOrDefault(static c => c.Kind == CategoryKinds.Income && c.Name == "Other income")
        ?? categories.Where(static c => c.Kind == CategoryKinds.Income && c.ArchivedAt == null).OrderBy(static c => c.Id).FirstOrDefault()
        ?? categories.Where(static c => c.Kind == CategoryKinds.Income).OrderBy(static c => c.Id).FirstOrDefault()
        ?? throw new InvalidOperationException("No income category is available for bank rounding adjustments.");

    private static CategoryEntity ResolveRoundingExpenseCategory(IEnumerable<CategoryEntity> categories) =>
        categories.FirstOrDefault(static c => c.Kind == CategoryKinds.Expense && c.Name == "Bank and card fees")
        ?? categories.Where(static c => c.Kind == CategoryKinds.Expense && c.ArchivedAt == null).OrderBy(static c => c.Id).FirstOrDefault()
        ?? categories.Where(static c => c.Kind == CategoryKinds.Expense).OrderBy(static c => c.Id).FirstOrDefault()
        ?? throw new InvalidOperationException("No expense category is available for bank rounding adjustments.");

    private static async Task<Dictionary<string, int>> ResolveSurvivingRoundingKeyOwnersAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var remainingPeriods = await db.StatementPeriods
            .AsNoTracking()
            .OrderBy(static p => p.DocumentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (remainingPeriods.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        var remainingDocIds = remainingPeriods.Select(static p => p.DocumentId).Distinct().ToList();
        var candidateSections = await db.StagedStatementSections
            .AsNoTracking()
            .Where(s => remainingDocIds.Contains(s.DocumentId) && s.RoundingAdjustmentsJson != null)
            .OrderBy(static s => s.DocumentId)
            .ThenBy(static s => s.SectionIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidateSections.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        var candidateDocIds = candidateSections.Select(static s => s.DocumentId).Distinct().ToList();
        var sectionCountsByDoc = await db.StagedStatementSections
            .AsNoTracking()
            .Where(s => candidateDocIds.Contains(s.DocumentId))
            .GroupBy(static s => s.DocumentId)
            .ToDictionaryAsync(static g => g.Key, static g => g.Count(), cancellationToken)
            .ConfigureAwait(false);

        var periodsByDoc = remainingPeriods
            .GroupBy(static p => p.DocumentId)
            .ToDictionary(static g => g.Key, static g => (IReadOnlyList<StatementPeriodEntity>)g.ToList());

        var candidateSectionIds = candidateSections.Select(static s => s.Id).ToList();
        var linesBySectionId = (await db.StagedStatementLines
                .AsNoTracking()
                .Where(l => candidateSectionIds.Contains(l.SectionId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .GroupBy(static l => l.SectionId)
            .ToDictionary(
                static g => g.Key,
                static g => (IReadOnlyDictionary<int, StagedStatementLineEntity>)g.ToDictionary(static x => x.LineIndex));

        var owners = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var section in candidateSections)
        {
            if (!periodsByDoc.TryGetValue(section.DocumentId, out var docPeriods))
            {
                continue;
            }

            var totalSections = sectionCountsByDoc.GetValueOrDefault(section.DocumentId, 1);
            var matchedPeriod = FindCommittedPeriod(section, docPeriods, totalSections);
            if (matchedPeriod is null)
            {
                continue;
            }

            var sectionLines = linesBySectionId.GetValueOrDefault(section.Id)
                ?? new Dictionary<int, StagedStatementLineEntity>();
            foreach (var adj in ParseRoundingAdjustments(section.RoundingAdjustmentsJson))
            {
                var key = ComputeRoundingKey(
                    matchedPeriod.AccountId,
                    section.PeriodEnd,
                    adj,
                    sectionLines);
                owners.TryAdd(key, section.DocumentId);
            }
        }

        return owners;
    }

    private sealed record StagedRoundingAdjustmentRecord(
        string Check,
        string Location,
        DateOnly PostingDate,
        int? LineIndex,
        decimal ExpectedBalance,
        decimal FoundBalance,
        decimal AccountDelta);

    internal async Task ExtractLlmDocumentAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new JobFailureException("document_not_found");

        doc.Status = DocumentStatuses.Parsing;
        doc.RejectCode = null;
        doc.RejectDetail = null;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var content = await db.SourceDocumentContents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.SourceDocumentId == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (content is null)
        {
            await RejectDocumentAsync(db, doc, "missing_content", "missing_content", "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException("missing_content");
        }

        WordDocument wordDocument;
        try
        {
            wordDocument = PdfWordReader.Read(content.Content, allowEmptyPages: true);
        }
        catch (PdfWordReadException ex)
        {
            var detail = Truncate(ex.Location is null ? ex.Code : $"{ex.Code} at {ex.Location}", MaxRejectDetailLength);
            await RejectDocumentAsync(db, doc, ex.Code, detail, ex.Location ?? "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, detail, ex);
        }

        var detectedType = DocumentTypeDetector.DetectPdfDocType(wordDocument);
        doc.DetectedDocType = detectedType;
        var effectiveType = doc.SelectedDocType
            ?? (doc.DocType != DocTypes.Unknown ? doc.DocType : detectedType);
        doc.DocType = effectiveType;

        if (!CardStatementExtraction.IsSupportedCardDocType(effectiveType))
        {
            await RejectDocumentAsync(db, doc, "unknown_layout", "unknown_layout at document", "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException("unknown_layout", "unknown_layout at document");
        }

        var request = CardStatementExtraction.BuildCardRequest(effectiveType, doc.Id, wordDocument);
        LlmStructuredResult llmResult;
        try
        {
            llmResult = await llmGateway.ExtractCardStatementAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (LlmGatewayException ex)
        {
            var safeDetail = Truncate(ex.Code, MaxRejectDetailLength);
            await RejectDocumentAsync(db, doc, ex.Code, safeDetail, "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException(ex.Code, safeDetail, ex);
        }

        var parserVersion = CardStatementExtraction.FormatParserVersion(request.PromptVersion, request.SchemaVersion);
        var verification = ExtractedStatementVerifier.Verify(
            effectiveType,
            llmResult.JsonPayload,
            llmResult.ModelReturned,
            parserVersion);

        if (!verification.Passed || verification.StagedStatement is null)
        {
            await extractionReviewService.CreateOpenReviewAsync(
                doc.Id,
                llmResult.LlmCallId > 0 ? llmResult.LlmCallId : null,
                llmResult.JsonPayload,
                verification.FailedCheck ?? "extraction_review_required",
                verification.FailedDetail ?? "extraction_review_required at document",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var stageSummary = await StageParsedStatementAsync(db, doc, verification.StagedStatement, now, cancellationToken)
            .ConfigureAwait(false);

        if (stageSummary is null)
        {
            await RejectDocumentAsync(db, doc, "no_statement_table", "no_statement_table at document", "document", cancellationToken)
                .ConfigureAwait(false);
            throw new JobFailureException("no_statement_table", "no_statement_table at document");
        }

        logger.Information(
            "Event {EventCode} document {DocumentId} pages {PageCount} sections {SectionCount} lines {LineCount} roundingAdjustments {RoundingAdjustmentCount}",
            LogEvents.DocumentParsed,
            doc.Id,
            verification.StagedStatement.PageCount,
            stageSummary.Value.SectionCount,
            stageSummary.Value.LineCount,
            stageSummary.Value.RoundingAdjustmentCount);
    }

    internal async Task RejectUnsupportedLlmDocumentAsync(int documentId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var doc = await db.SourceDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            .ConfigureAwait(false);

        if (doc is null)
        {
            throw new JobFailureException("document_not_found");
        }

        await RejectDocumentAsync(db, doc, "unknown_layout", "unknown_layout at document", "document", cancellationToken)
            .ConfigureAwait(false);
        throw new JobFailureException("unknown_layout", "unknown_layout at document");
    }

    internal static async Task<(int SectionCount, int LineCount, int RoundingAdjustmentCount)?> StageParsedStatementAsync(
        TrueTallyDbContext db,
        SourceDocumentEntity doc,
        ParsedStatement parsed,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var preferredInstitutions = parsed.DocType switch
        {
            DocTypes.SbiStatement => new[] { Institutions.Sbi },
            DocTypes.AxisStatement or DocTypes.AxisCard => new[] { Institutions.Axis },
            DocTypes.SbiCard => new[] { Institutions.SbiCard, Institutions.Sbi },
            DocTypes.IciciCard => new[] { Institutions.Icici },
            DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings => new[] { Institutions.Indmoney },
            _ => Array.Empty<string>(),
        };

        var activeAccountsQuery = db.Accounts
            .AsNoTracking()
            .Where(static a => a.ArchivedAt == null);
        if (preferredInstitutions.Length > 0)
        {
            activeAccountsQuery = activeAccountsQuery.Where(a => preferredInstitutions.Contains(a.Institution));
        }

        var activeAccounts = await activeAccountsQuery
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var oldSections = await db.StagedStatementSections
            .Where(s => s.DocumentId == doc.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (oldSections.Count > 0)
        {
            db.StagedStatementSections.RemoveRange(oldSections);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var nonEmptySections = parsed.NonEmptySections;
        if (nonEmptySections.Count == 0)
        {
            return null;
        }

        int? documentLevelAccountId = null;
        var totalLines = 0;
        var totalRoundingAdjustments = 0;

        foreach (var section in nonEmptySections)
        {
            int? matchedAccountId = null;
            var trailingDigits = !string.IsNullOrEmpty(section.MaskedLast4)
                ? section.MaskedLast4
                : ExtractedStatementVerifier.ExtractTrailingDigits(section.MaskedAccountNumber);

            if (!string.IsNullOrEmpty(trailingDigits))
            {
                var expectedKind = section.AccountType.Contains("CARD", StringComparison.OrdinalIgnoreCase)
                    || parsed.DocType is DocTypes.AxisCard or DocTypes.SbiCard or DocTypes.IciciCard
                        ? AccountKinds.CreditCard
                        : section.IsLiabilityAccount
                            ? AccountKinds.Loan
                            : AccountKinds.Savings;

                var matchingByDigits = trailingDigits.Length == 4
                    ? activeAccounts
                        .Where(a => string.Equals(a.MaskedIdentifier, trailingDigits, StringComparison.Ordinal))
                        .ToList()
                    : activeAccounts
                        .Where(a => !string.IsNullOrWhiteSpace(a.MaskedIdentifier)
                            && a.MaskedIdentifier.EndsWith(trailingDigits, StringComparison.Ordinal))
                        .ToList();

                var kindPreferred = matchingByDigits.Where(a => a.Kind == expectedKind).ToList();
                if (kindPreferred.Count == 1)
                {
                    matchedAccountId = kindPreferred[0].Id;
                }
                else if (matchingByDigits.Count == 1)
                {
                    matchedAccountId = matchingByDigits[0].Id;
                }
            }

            if (matchedAccountId is null
                && parsed.DocType is DocTypes.IndmoneyLrs or DocTypes.IndmoneyWallet or DocTypes.IndmoneyHoldings)
            {
                var usBrokers = activeAccounts
                    .Where(static a => a.Kind == AccountKinds.UsBroker)
                    .ToList();
                if (usBrokers.Count == 1)
                {
                    matchedAccountId = usBrokers[0].Id;
                }
            }

            if (documentLevelAccountId is null && matchedAccountId is int matched && !section.IsLiabilityAccount)
            {
                documentLevelAccountId = matched;
            }

            var stagedSection = new StagedStatementSectionEntity
            {
                DocumentId = doc.Id,
                SectionIndex = section.SectionIndex,
                AccountType = Truncate(section.AccountType, 40),
                IsLiability = section.IsLiabilityAccount,
                MaskedAccountNumber = section.MaskedAccountNumber is null ? null : Truncate(section.MaskedAccountNumber, 32),
                MaskedLast4 = section.MaskedLast4,
                MatchedAccountId = matchedAccountId,
                PeriodStart = section.PeriodStart,
                PeriodEnd = section.PeriodEnd,
                OpeningBalance = section.OpeningBalance.Amount,
                ClosingBalance = section.ClosingBalance.Amount,
                RoundingAdjustmentsJson = SerializeRoundingAdjustments(section.RoundingAdjustments),
                CreatedAt = now,
            };
            totalRoundingAdjustments += section.RoundingAdjustments.Count;

            db.StagedStatementSections.Add(stagedSection);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            foreach (var line in section.Lines)
            {
                db.StagedStatementLines.Add(new StagedStatementLineEntity
                {
                    SectionId = stagedSection.Id,
                    DocumentId = doc.Id,
                    LineIndex = line.LineIndex,
                    PostingDate = line.PostingDate,
                    ValueDate = line.ValueDate,
                    Amount = line.Amount.Amount,
                    Direction = line.Direction,
                    Reference = line.Reference,
                    Occurrence = line.Occurrence,
                    Description = line.Description,
                    RunningBalance = line.RunningBalance.Amount,
                    Channel = line.Channel,
                    UpiKind = line.UpiKind,
                    CounterpartyName = line.CounterpartyName,
                    CounterpartyVpa = line.CounterpartyVpa,
                    CounterpartyBank = line.CounterpartyBank,
                    Page = line.Page,
                    RowOnPage = line.RowOnPage,
                    CreatedAt = now,
                });
                totalLines++;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (documentLevelAccountId is null)
        {
            documentLevelAccountId = await db.StagedStatementSections
                .AsNoTracking()
                .Where(s => s.DocumentId == doc.Id && s.MatchedAccountId != null)
                .OrderBy(static s => s.SectionIndex)
                .Select(static s => s.MatchedAccountId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        doc.PageCount = (short)parsed.PageCount;
        doc.ParserName = parsed.ParserName;
        doc.ParserVersion = parsed.ParserVersion;
        doc.AccountId = documentLevelAccountId ?? doc.SelectedAccountId;
        doc.Status = DocumentStatuses.Parsed;
        doc.RejectCode = null;
        doc.RejectDetail = null;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return (nonEmptySections.Count, totalLines, totalRoundingAdjustments);
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    [GeneratedRegex(@"^(?<check>[a-z0-9_]+)\s+at\s+(?<location>[^:]+)(?::\s*expected\s+(?<expected>[^,]+),\s*found\s+(?<found>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex RejectDetailRegex();
}
