using System.Text.Json;
using System.Text.Json.Serialization;
using TrueTally.Api.Auth;
using TrueTally.Api.Documents;
using TrueTally.Api.Http;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public sealed record DocumentDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("docType")] string DocType,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("originalFilename")] string OriginalFilename,
    [property: JsonPropertyName("pageCount")] int? PageCount,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("rejectCode")] string? RejectCode,
    [property: JsonPropertyName("rejectDetail")] string? RejectDetail,
    [property: JsonPropertyName("parserName")] string? ParserName,
    [property: JsonPropertyName("parserVersion")] string? ParserVersion,
    [property: JsonPropertyName("receivedAt")] string ReceivedAt,
    [property: JsonPropertyName("committedAt")] string? CommittedAt,
    [property: JsonPropertyName("jobId")] int? JobId);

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
    [property: JsonPropertyName("transferState")] string? TransferState);

public sealed record PossibleDuplicateDto(
    [property: JsonPropertyName("lineIndex")] int LineIndex,
    [property: JsonPropertyName("line")] PreviewLineDto Line,
    [property: JsonPropertyName("matches")] IReadOnlyList<LineDto> Matches);

public sealed record ImportCheckDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("passed")] bool Passed);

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
    [property: JsonPropertyName("overlapsClosedMonth")] string? OverlapsClosedMonth,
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
    [property: JsonPropertyName("labelsDeleted")] int LabelsDeleted,
    [property: JsonPropertyName("transferLinksDeleted")] int TransferLinksDeleted,
    [property: JsonPropertyName("monthClosesDeleted")] int MonthClosesDeleted,
    [property: JsonPropertyName("importSessionsDeleted")] int ImportSessionsDeleted,
    [property: JsonPropertyName("jobsDeleted")] int JobsDeleted);

public static class DocumentEndpoints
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
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Invalid document status filter.");
            }

            var effectiveLimit = limit ?? 50;
            if (effectiveLimit is < 1 or > 200)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "limit must be between 1 and 200.");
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
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "multipart/form-data request is required.");
            }

            var form = await context.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            var files = form.Files.GetFiles("files");
            if (files.Count == 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "At least one file in field 'files' is required.");
            }

            long totalSize = 0;
            var payloads = new List<UploadedFilePayload>(files.Count);
            foreach (var formFile in files)
            {
                totalSize += formFile.Length;
                if (formFile.Length > MaxUploadBytes || totalSize > MaxUploadBytes)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status413PayloadTooLarge, "payload_too_large", "Payload too large", "Uploaded files exceed maximum size.");
                }

                await using var ms = new MemoryStream((int)Math.Min(formFile.Length, MaxUploadBytes));
                await formFile.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                payloads.Add(new UploadedFilePayload(formFile.FileName, ms.ToArray()));
            }

            var results = await importService.UploadDocumentsAsync(payloads, cancellationToken)
                .ConfigureAwait(false);
            return Results.Accepted(value: results);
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

        endpoints.MapGet("/api/documents/{documentId:int}/preview", async (
            int documentId,
            int? sectionIndex,
            DocumentImportService importService,
            CancellationToken cancellationToken) =>
        {
            if (sectionIndex is < 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "sectionIndex must be non-negative.");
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
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Commit body must be a JSON object.");
                    }

                    int? accountId = null;
                    if (json.RootElement.TryGetProperty("accountId", out var accountEl) && accountEl.ValueKind != JsonValueKind.Null)
                    {
                        if (accountEl.ValueKind != JsonValueKind.Number || !accountEl.TryGetInt32(out var aid))
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "accountId must be an integer.");
                        }
                        accountId = aid;
                    }

                    int? sectionIndex = null;
                    if (json.RootElement.TryGetProperty("sectionIndex", out var secEl) && secEl.ValueKind != JsonValueKind.Null)
                    {
                        if (secEl.ValueKind != JsonValueKind.Number || !secEl.TryGetInt32(out var si) || si < 0)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "sectionIndex must be a non-negative integer.");
                        }
                        sectionIndex = si;
                    }

                    List<DuplicateDecisionInput>? decisions = null;
                    if (json.RootElement.TryGetProperty("duplicateDecisions", out var decEl) && decEl.ValueKind != JsonValueKind.Null)
                    {
                        if (decEl.ValueKind != JsonValueKind.Array)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "duplicateDecisions must be an array.");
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
                                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Each duplicate decision must include lineIndex and decision.");
                            }

                            decisions.Add(new DuplicateDecisionInput(li, decStr));
                        }
                    }

                    input = new CommitImportInput(accountId, sectionIndex, decisions);
                }
                catch (JsonException)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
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
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Validation failed",
                        "Request body must be a JSON object.");
                }

                if (!json.RootElement.TryGetProperty("passphrase", out var passEl)
                    || passEl.ValueKind != JsonValueKind.String
                    || passEl.GetString() is not { } passStr
                    || string.IsNullOrEmpty(passStr)
                    || passStr.Length > 200)
                {
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Validation failed",
                        "Passphrase must be 1 to 200 characters.");
                }

                if (!json.RootElement.TryGetProperty("confirmWipe", out var confirmEl)
                    || (confirmEl.ValueKind != JsonValueKind.True && confirmEl.ValueKind != JsonValueKind.False)
                    || !confirmEl.GetBoolean())
                {
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Validation failed",
                        "You must explicitly confirm the data wipe.");
                }

                passphrase = passStr;
                confirmWipe = true;
            }
            catch (JsonException)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    "validation_failed",
                    "Validation failed",
                    "Request body must be valid JSON.");
            }

            if (!confirmWipe)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    "validation_failed",
                    "Validation failed",
                    "You must explicitly confirm the data wipe.");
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
}
