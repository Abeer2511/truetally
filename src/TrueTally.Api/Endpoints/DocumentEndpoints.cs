using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TrueTally.Api.Auth;
using TrueTally.Api.Documents;
using TrueTally.Api.Http;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public sealed record DocumentDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("docType")] string DocType,
    [property: JsonPropertyName("selectedDocType")] string? SelectedDocType,
    [property: JsonPropertyName("detectedDocType")] string? DetectedDocType,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("selectedAccountId")] int? SelectedAccountId,
    [property: JsonPropertyName("originalFilename")] string OriginalFilename,
    [property: JsonPropertyName("pageCount")] int? PageCount,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("rejectCode")] string? RejectCode,
    [property: JsonPropertyName("rejectDetail")] string? RejectDetail,
    [property: JsonPropertyName("parserName")] string? ParserName,
    [property: JsonPropertyName("parserVersion")] string? ParserVersion,
    [property: JsonPropertyName("mismatchWarnings")] IReadOnlyList<string> MismatchWarnings,
    [property: JsonPropertyName("receivedAt")] string ReceivedAt,
    [property: JsonPropertyName("committedAt")] string? CommittedAt,
    [property: JsonPropertyName("jobId")] int? JobId);

public sealed record DocumentParseDiagnosticsDto(
    [property: JsonPropertyName("documentId")] int DocumentId,
    [property: JsonPropertyName("docType")] string DocType,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("rejectCode")] string? RejectCode,
    [property: JsonPropertyName("rejectDetail")] string? RejectDetail,
    [property: JsonPropertyName("extractionReviewId")] int? ExtractionReviewId,
    [property: JsonPropertyName("failedCheck")] string? FailedCheck,
    [property: JsonPropertyName("failedDetail")] string? FailedDetail,
    [property: JsonPropertyName("extractedJson")] string? ExtractedJson,
    [property: JsonPropertyName("sourcePages")] IReadOnlyList<ExtractionReviewPageTextDto> SourcePages);

public sealed record UploadResultDto(
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("documentId")] int? DocumentId,
    [property: JsonPropertyName("jobId")] int? JobId);

public sealed record PreviewLineDto(
    [property: JsonPropertyName("postingDate")] string PostingDate,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("direction")] string Direction,
    [property: JsonPropertyName("reference")] string? Reference,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("runningBalance")] string? RunningBalance,
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("rowOnPage")] int RowOnPage);

public sealed record SplitDto(
    [property: JsonPropertyName("categoryId")] int? CategoryId,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("bucket")] string? Bucket);

public sealed record LineDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("lineKey")] string LineKey,
    [property: JsonPropertyName("postingDate")] string PostingDate,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("direction")] string Direction,
    [property: JsonPropertyName("reference")] string? Reference,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("runningBalance")] string? RunningBalance,
    [property: JsonPropertyName("channel")] string Channel,
    [property: JsonPropertyName("upiKind")] string? UpiKind,
    [property: JsonPropertyName("counterpartyName")] string? CounterpartyName,
    [property: JsonPropertyName("counterpartyVpa")] string? CounterpartyVpa,
    [property: JsonPropertyName("labelSource")] string LabelSource,
    [property: JsonPropertyName("ruleId")] int? RuleId,
    [property: JsonPropertyName("entryKind")] string EntryKind,
    [property: JsonPropertyName("counterpartyId")] int? CounterpartyId,
    [property: JsonPropertyName("categoryId")] int? CategoryId,
    [property: JsonPropertyName("bucket")] string? Bucket,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("decideLater")] bool DecideLater,
    [property: JsonPropertyName("splits")] IReadOnlyList<SplitDto> Splits,
    [property: JsonPropertyName("entryId")] long? EntryId,
    [property: JsonPropertyName("transferState")] string? TransferState,
    [property: JsonPropertyName("sourceDocumentId")] int? SourceDocumentId,
    [property: JsonPropertyName("sourceFilename")] string? SourceFilename);

public sealed record PossibleDuplicateDto(
    [property: JsonPropertyName("lineIndex")] int LineIndex,
    [property: JsonPropertyName("line")] PreviewLineDto Line,
    [property: JsonPropertyName("matches")] IReadOnlyList<LineDto> Matches);

public sealed record ImportCheckDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("passed")] bool Passed);

public sealed record RoundingAdjustmentDto(
    [property: JsonPropertyName("check")] string Check,
    [property: JsonPropertyName("location")] string Location,
    [property: JsonPropertyName("postingDate")] string PostingDate,
    [property: JsonPropertyName("expectedBalance")] string ExpectedBalance,
    [property: JsonPropertyName("foundBalance")] string FoundBalance,
    [property: JsonPropertyName("accountDelta")] string AccountDelta);

public sealed record ImportPreviewSectionDto(
    [property: JsonPropertyName("sectionIndex")] int SectionIndex,
    [property: JsonPropertyName("accountType")] string AccountType,
    [property: JsonPropertyName("maskedAccountNumber")] string? MaskedAccountNumber,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("periodStart")] string PeriodStart,
    [property: JsonPropertyName("periodEnd")] string PeriodEnd,
    [property: JsonPropertyName("openingBalance")] string OpeningBalance,
    [property: JsonPropertyName("closingBalance")] string ClosingBalance,
    [property: JsonPropertyName("totalLines")] int TotalLines,
    [property: JsonPropertyName("committed")] bool Committed);

public sealed record ImportPreviewDto(
    [property: JsonPropertyName("documentId")] int DocumentId,
    [property: JsonPropertyName("sectionIndex")] int SectionIndex,
    [property: JsonPropertyName("docType")] string DocType,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("candidateAccountIds")] IReadOnlyList<int> CandidateAccountIds,
    [property: JsonPropertyName("periodStart")] string PeriodStart,
    [property: JsonPropertyName("periodEnd")] string PeriodEnd,
    [property: JsonPropertyName("openingBalance")] string OpeningBalance,
    [property: JsonPropertyName("closingBalance")] string ClosingBalance,
    [property: JsonPropertyName("totalLines")] int TotalLines,
    [property: JsonPropertyName("newLines")] int NewLines,
    [property: JsonPropertyName("existingLines")] int ExistingLines,
    [property: JsonPropertyName("possibleDuplicates")] IReadOnlyList<PossibleDuplicateDto> PossibleDuplicates,
    [property: JsonPropertyName("lines")] IReadOnlyList<PreviewLineDto> Lines,
    [property: JsonPropertyName("checks")] IReadOnlyList<ImportCheckDto> Checks,
    [property: JsonPropertyName("roundingAdjustments")] IReadOnlyList<RoundingAdjustmentDto> RoundingAdjustments,
    [property: JsonPropertyName("overlapsClosedMonth")] string? OverlapsClosedMonth,
    [property: JsonPropertyName("mismatchWarnings")] IReadOnlyList<string> MismatchWarnings,
    [property: JsonPropertyName("committed")] bool Committed,
    [property: JsonPropertyName("sections")] IReadOnlyList<ImportPreviewSectionDto> Sections);

public sealed record ImportResultDto(
    [property: JsonPropertyName("documentId")] int DocumentId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("linesAdded")] int LinesAdded,
    [property: JsonPropertyName("linesAlreadyPresent")] int LinesAlreadyPresent,
    [property: JsonPropertyName("linesRemoved")] int LinesRemoved,
    [property: JsonPropertyName("reopenedMonths")] IReadOnlyList<string> ReopenedMonths);

public sealed record ResetImportsResultDto(
    [property: JsonPropertyName("backupRunId")] int BackupRunId,
    [property: JsonPropertyName("documentsDeleted")] int DocumentsDeleted,
    [property: JsonPropertyName("linesDeleted")] int LinesDeleted,
    [property: JsonPropertyName("entriesDeleted")] int EntriesDeleted,
    [property: JsonPropertyName("manualEntriesDeleted")] int ManualEntriesDeleted,
    [property: JsonPropertyName("accountsOpeningReset")] int AccountsOpeningReset,
    [property: JsonPropertyName("labelsDeleted")] int LabelsDeleted,
    [property: JsonPropertyName("transferLinksDeleted")] int TransferLinksDeleted,
    [property: JsonPropertyName("monthClosesDeleted")] int MonthClosesDeleted,
    [property: JsonPropertyName("importSessionsDeleted")] int ImportSessionsDeleted,
    [property: JsonPropertyName("jobsDeleted")] int JobsDeleted);

public static partial class DocumentEndpoints
{
    public const long MaxUploadBytes = 50L * 1024L * 1024L;

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/documents", async (
            string? status,
            int? limit,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            if (status is not null && !DocumentStatuses.All.Contains(status))
            {
                return ApiMessages.ValidationProblem("Please select a valid document status filter.");
            }

            var effectiveLimit = limit ?? 50;
            if (effectiveLimit is < 1 or > 200)
            {
                return ApiMessages.ValidationProblem("Page size must be between 1 and 200.");
            }

            var docs = await importService.ListDocumentsAsync(status, effectiveLimit, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(docs);
        });

        endpoints.MapPost("/api/documents", async (
            HttpContext context,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            if (!context.Request.HasFormContentType)
            {
                return ApiMessages.ValidationProblem("Please upload files using the upload drop zone.");
            }

            var form = await context.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            var files = form.Files.GetFiles("files");
            if (files.Count == 0)
            {
                return ApiMessages.ValidationProblem("Choose at least one statement file to upload.");
            }

            string? selectedDocType = null;
            if (form.TryGetValue("docType", out var docTypeValues))
            {
                var rawDocType = docTypeValues.ToString().Trim();
                if (!string.IsNullOrEmpty(rawDocType)
                    && !string.Equals(rawDocType, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    if (!DocTypes.All.Contains(rawDocType) || rawDocType == DocTypes.Unknown)
                    {
                        return ApiMessages.ValidationProblem("Please select a valid document type or Auto-detect.");
                    }

                    selectedDocType = rawDocType;
                }
            }

            int? selectedAccountId = null;
            if (form.TryGetValue("accountId", out var accountValues))
            {
                var rawAccountId = accountValues.ToString().Trim();
                if (!string.IsNullOrEmpty(rawAccountId)
                    && !string.Equals(rawAccountId, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(rawAccountId, out var parsedAccountId) || parsedAccountId <= 0)
                    {
                        return ApiMessages.ValidationProblem("Please select a valid account or Auto-detect.");
                    }

                    selectedAccountId = parsedAccountId;
                }
            }

            long totalSize = 0;
            var payloads = new List<UploadedFilePayload>(files.Count);
            foreach (var formFile in files)
            {
                totalSize += formFile.Length;
                if (formFile.Length > MaxUploadBytes || totalSize > MaxUploadBytes)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status413PayloadTooLarge, "payload_too_large", "File too large", "Uploaded files exceed the maximum size limit.");
                }

                await using var ms = new MemoryStream((int)Math.Min(formFile.Length, MaxUploadBytes));
                await formFile.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                payloads.Add(new UploadedFilePayload(formFile.FileName, ms.ToArray()));
            }

            try
            {
                var results = await importService.UploadDocumentsAsync(
                    payloads,
                    selectedDocType,
                    selectedAccountId,
                    cancellationToken).ConfigureAwait(false);
                return Results.Accepted(value: results);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/documents/{documentId:int}/retry", async (
            int documentId,
            HttpContext context,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            var hasDocType = false;
            string? docTypeOverride = null;
            var hasAccountId = false;
            int? accountIdOverride = null;

            if (context.Request.ContentLength is > 0 || context.Request.ContentType is not null)
            {
                try
                {
                    using var json = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    if (json.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                    }

                    if (json.RootElement.TryGetProperty("docType", out var dtEl))
                    {
                        hasDocType = true;
                        if (dtEl.ValueKind == JsonValueKind.Null)
                        {
                            docTypeOverride = null;
                        }
                        else if (dtEl.ValueKind == JsonValueKind.String)
                        {
                            var rawDt = dtEl.GetString()?.Trim();
                            if (string.IsNullOrEmpty(rawDt) || string.Equals(rawDt, "auto", StringComparison.OrdinalIgnoreCase))
                            {
                                docTypeOverride = null;
                            }
                            else if (!DocTypes.All.Contains(rawDt) || rawDt == DocTypes.Unknown)
                            {
                                return ApiMessages.ValidationProblem("Please select a valid document type or Auto-detect.");
                            }
                            else
                            {
                                docTypeOverride = rawDt;
                            }
                        }
                        else
                        {
                            return ApiMessages.ValidationProblem("Document type must be a valid type or null.");
                        }
                    }

                    if (json.RootElement.TryGetProperty("accountId", out var accEl))
                    {
                        hasAccountId = true;
                        if (accEl.ValueKind == JsonValueKind.Null)
                        {
                            accountIdOverride = null;
                        }
                        else if (accEl.ValueKind == JsonValueKind.Number && accEl.TryGetInt32(out var aid) && aid > 0)
                        {
                            accountIdOverride = aid;
                        }
                        else
                        {
                            return ApiMessages.ValidationProblem("Selected account must be a valid account or null.");
                        }
                    }
                }
                catch (JsonException)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }
            }

            try
            {
                var jobRef = await importService.RetryDocumentAsync(
                    documentId,
                    hasDocType,
                    docTypeOverride,
                    hasAccountId,
                    accountIdOverride,
                    cancellationToken).ConfigureAwait(false);
                return Results.Accepted($"/api/jobs/{jobRef.JobId}", jobRef);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapGet("/api/documents/{documentId:int}", async (
            int documentId,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            var doc = await importService.GetDocumentAsync(documentId, cancellationToken)
                .ConfigureAwait(false);
            if (doc is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Document not found");
            }

            return Results.Ok(doc);
        });

        endpoints.MapGet("/api/documents/{documentId:int}/diagnostics", async (
            int documentId,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            var diagnostics = await importService.GetDocumentParseDiagnosticsAsync(documentId, cancellationToken)
                .ConfigureAwait(false);
            if (diagnostics is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Document not found");
            }

            return Results.Ok(diagnostics);
        });

        endpoints.MapGet("/api/documents/{documentId:int}/preview", async (
            int documentId,
            int? sectionIndex,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            if (sectionIndex is < 0)
            {
                return ApiMessages.ValidationProblem("Selected statement section is invalid.");
            }

            try
            {
                var preview = await importService.GetImportPreviewAsync(documentId, sectionIndex, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(preview);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/documents/{documentId:int}/commit", async (
            int documentId,
            HttpContext context,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            CommitImportInput? input = null;
            if (context.Request.ContentLength is > 0 || context.Request.ContentType is not null)
            {
                try
                {
                    using var json = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    if (json.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                    }

                    int? accountId = null;
                    if (json.RootElement.TryGetProperty("accountId", out var accountEl) && accountEl.ValueKind != JsonValueKind.Null)
                    {
                        if (accountEl.ValueKind != JsonValueKind.Number || !accountEl.TryGetInt32(out var aid))
                        {
                            return ApiMessages.ValidationProblem("Please select a valid account.");
                        }
                        accountId = aid;
                    }

                    int? sectionIndex = null;
                    if (json.RootElement.TryGetProperty("sectionIndex", out var secEl) && secEl.ValueKind != JsonValueKind.Null)
                    {
                        if (secEl.ValueKind != JsonValueKind.Number || !secEl.TryGetInt32(out var si) || si < 0)
                        {
                            return ApiMessages.ValidationProblem("Selected statement section is invalid.");
                        }
                        sectionIndex = si;
                    }

                    List<DuplicateDecisionInput>? decisions = null;
                    if (json.RootElement.TryGetProperty("duplicateDecisions", out var decEl) && decEl.ValueKind != JsonValueKind.Null)
                    {
                        if (decEl.ValueKind != JsonValueKind.Array)
                        {
                            return ApiMessages.ValidationProblem("Duplicate row selections could not be read.");
                        }

                        decisions = [];
                        foreach (var item in decEl.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object
                                || !item.TryGetProperty("lineIndex", out var liEl)
                                || !liEl.TryGetInt32(out var li)
                                || !item.TryGetProperty("decision", out var dEl)
                                || dEl.ValueKind != JsonValueKind.String
                                || dEl.GetString() is not { } decStr)
                            {
                                return ApiMessages.ValidationProblem("Each possible duplicate must specify whether to Keep or Skip.");
                            }

                            decisions.Add(new DuplicateDecisionInput(li, decStr));
                        }
                    }

                    decimal? usdInrRate = null;
                    if (json.RootElement.TryGetProperty("usdInrRate", out var rateEl) && rateEl.ValueKind != JsonValueKind.Null)
                    {
                        if (rateEl.ValueKind != JsonValueKind.String
                            || rateEl.GetString()?.Trim() is not { } rateStr
                            || !UsdInrRateRegex().IsMatch(rateStr)
                            || !decimal.TryParse(rateStr, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsedRate)
                            || parsedRate <= 0m)
                        {
                            return ApiMessages.ValidationProblem("USD to INR rate must be a positive number with up to 6 decimal places.");
                        }

                        usdInrRate = parsedRate;
                    }

                    input = new CommitImportInput(accountId, sectionIndex, decisions, usdInrRate);
                }
                catch (JsonException)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }
            }

            try
            {
                var result = await importService.CommitImportAsync(documentId, input, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/documents/{documentId:int}/undo", async (
            int documentId,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await importService.UndoImportAsync(documentId, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/imports/reset", async (
            HttpContext context,
            SessionService sessionService,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            string? passphrase = null;
            var confirmWipe = false;

            try
            {
                using var json = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                if (json.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (!json.RootElement.TryGetProperty("passphrase", out var passEl)
                    || passEl.ValueKind != JsonValueKind.String
                    || passEl.GetString() is not { } passStr
                    || string.IsNullOrEmpty(passStr)
                    || passStr.Length > 200)
                {
                    return ApiMessages.ValidationProblem("Enter a passphrase between 1 and 200 characters.");
                }

                if (!json.RootElement.TryGetProperty("confirmWipe", out var confirmEl)
                    || (confirmEl.ValueKind != JsonValueKind.True && confirmEl.ValueKind != JsonValueKind.False)
                    || !confirmEl.GetBoolean())
                {
                    return ApiMessages.ValidationProblem("Tick the confirmation box before resetting imported data.");
                }

                passphrase = passStr;
                confirmWipe = true;
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            if (!confirmWipe)
            {
                return ApiMessages.ValidationProblem("Tick the confirmation box before resetting imported data.");
            }

            var verification = await sessionService.VerifyPassphraseAsync(passphrase, cancellationToken)
                .ConfigureAwait(false);

            if (verification.Outcome == UnlockOutcome.TooManyAttempts)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status429TooManyRequests,
                    code: "too_many_attempts",
                    title: "Too many attempts",
                    detail: "Verification is temporarily locked after 5 wrong passphrases.");
            }

            if (verification.Outcome != UnlockOutcome.Unlocked)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status401Unauthorized,
                    code: "wrong_passphrase",
                    title: "Wrong passphrase",
                    detail: "The passphrase did not match.");
            }

            try
            {
                var result = await importService.ResetImportsAsync(cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        return endpoints;
    }

    private static IResult ToProblemResult(DocumentImportProblemException ex) =>
        TrueTallyProblem.Result(
            status: ex.StatusCode,
            code: ex.Code,
            title: ex.Title,
            detail: ex.Message,
            check: ex.Check,
            location: ex.Location,
            expected: ex.Expected,
            found: ex.Found);

    [GeneratedRegex(@"^\d{1,12}(?:\.\d{1,6})?$", RegexOptions.CultureInvariant)]
    private static partial Regex UsdInrRateRegex();
}
