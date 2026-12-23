using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public sealed record LineRefDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("lineKey")] string LineKey);

public sealed record PostingDto(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("categoryId")] int? CategoryId,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("originalAmount")] string? OriginalAmount,
    [property: JsonPropertyName("originalCurrency")] string? OriginalCurrency,
    [property: JsonPropertyName("fxRate")] string? FxRate,
    [property: JsonPropertyName("bucket")] string Bucket,
    [property: JsonPropertyName("memo")] string? Memo);

public sealed record EntryDto(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("entryDate")] string EntryDate,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("source")] LineRefDto? Source,
    [property: JsonPropertyName("documentId")] int? DocumentId,
    [property: JsonPropertyName("reversesEntryId")] long? ReversesEntryId,
    [property: JsonPropertyName("postings")] IReadOnlyList<PostingDto> Postings);

public sealed record PagedResultDto<T>(
    [property: JsonPropertyName("items")] IReadOnlyList<T> Items,
    [property: JsonPropertyName("nextCursor")] string? NextCursor);

public sealed record LinesPagedResultDto(
    [property: JsonPropertyName("items")] IReadOnlyList<LineDto> Items,
    [property: JsonPropertyName("nextCursor")] string? NextCursor,
    [property: JsonPropertyName("totalCount")] int TotalCount,
    [property: JsonPropertyName("page")] int? Page,
    [property: JsonPropertyName("pageSize")] int PageSize);

public sealed record EntriesPagedResultDto(
    [property: JsonPropertyName("items")] IReadOnlyList<EntryDto> Items,
    [property: JsonPropertyName("nextCursor")] string? NextCursor,
    [property: JsonPropertyName("totalCount")] int TotalCount,
    [property: JsonPropertyName("page")] int? Page,
    [property: JsonPropertyName("pageSize")] int PageSize);

public sealed record BulkLabelResultDto(
    [property: JsonPropertyName("updated")] int Updated,
    [property: JsonPropertyName("items")] IReadOnlyList<LineDto> Items);

public static class LineDtoMapper
{
    public static async Task<Dictionary<int, string>> LoadSourceFilenamesAsync(
        TrueTallyDbContext db,
        IEnumerable<StatementLineEntity> lines,
        CancellationToken cancellationToken)
    {
        var docIds = lines
            .Where(static l => l.FirstDocumentId > 0)
            .Select(static l => l.FirstDocumentId)
            .Distinct()
            .ToList();

        if (docIds.Count == 0)
        {
            return [];
        }

        return await db.SourceDocuments
            .AsNoTracking()
            .Where(d => docIds.Contains(d.Id))
            .ToDictionaryAsync(static d => d.Id, static d => d.OriginalFilename, cancellationToken)
            .ConfigureAwait(false);
    }

    public static LineDto ToLineDto(
        StatementLineEntity line,
        LabelEntity? label,
        IReadOnlyList<LabelSplitEntity> splits,
        EntryEntity? entry,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById,
        string? transferState = null,
        ResolvedClassification? ruleClassification = null,
        string? sourceFilename = null)
    {
        var hasManualLabel = label is not null && label.Source == LabelSources.Manual;
        var labelSource = hasManualLabel
            ? "manual"
            : ruleClassification?.LabelSource == "rule"
                ? "rule"
                : "none";

        string? effectiveBucket = null;
        if (hasManualLabel)
        {
            if (!string.IsNullOrWhiteSpace(label!.Bucket))
            {
                effectiveBucket = label.Bucket;
            }
            else if (label.CategoryId is int categoryId && categoriesById.TryGetValue(categoryId, out var category))
            {
                effectiveBucket = category.DefaultBucket;
            }
        }
        else if (ruleClassification?.LabelSource == "rule")
        {
            effectiveBucket = ruleClassification.Bucket;
        }

        var splitDtos = splits
            .OrderBy(static s => s.Id)
            .Select(s =>
            {
                var splitBucket = !string.IsNullOrWhiteSpace(s.Bucket)
                    ? s.Bucket
                    : s.CategoryId is int splitCategoryId && categoriesById.TryGetValue(splitCategoryId, out var splitCategory)
                        ? splitCategory.DefaultBucket
                        : null;

                return new SplitDto(
                    CategoryId: s.CategoryId,
                    AccountId: s.AccountId,
                    Amount: Money.FromDecimal(s.Amount).ToApiString(),
                    Bucket: splitBucket);
            })
            .ToList();

        return new LineDto(
            AccountId: line.AccountId,
            LineKey: line.LineKey,
            PostingDate: line.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Amount: Money.FromDecimal(line.Amount).ToApiString(),
            Direction: line.Direction,
            Reference: line.Reference,
            Description: line.Description,
            RunningBalance: line.RunningBalance is decimal rb ? Money.FromDecimal(rb).ToApiString() : null,
            Channel: line.Channel,
            UpiKind: line.UpiKind,
            CounterpartyName: line.CounterpartyName,
            CounterpartyVpa: line.CounterpartyVpa,
            LabelSource: labelSource,
            RuleId: hasManualLabel ? null : ruleClassification?.RuleId,
            EntryKind: entry?.Kind ?? label?.EntryKind ?? ruleClassification?.EffectiveEntryKind ?? EntryKinds.Unclassified,
            CounterpartyId: hasManualLabel ? label?.CounterpartyId : ruleClassification?.CounterpartyId,
            CategoryId: hasManualLabel ? label?.CategoryId : ruleClassification?.CategoryId,
            Bucket: effectiveBucket,
            Note: label?.Note,
            DecideLater: label?.DecideLater ?? false,
            Splits: splitDtos,
            EntryId: entry?.Id,
            TransferState: transferState,
            SourceDocumentId: line.FirstDocumentId > 0 ? line.FirstDocumentId : null,
            SourceFilename: sourceFilename);
    }

    public static EntryDto ToEntryDto(
        EntryEntity entry,
        StatementLineEntity? sourceLine,
        IReadOnlyList<PostingEntity> postings,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById)
    {
        var postingDtos = postings
            .OrderBy(static p => p.Id)
            .Select(p =>
            {
                var bucket = !string.IsNullOrWhiteSpace(p.BucketOverride)
                    ? p.BucketOverride
                    : p.CategoryId is int categoryId && categoriesById.TryGetValue(categoryId, out var category)
                        ? category.DefaultBucket
                        : Buckets.None;

                return new PostingDto(
                    Id: p.Id,
                    AccountId: p.AccountId,
                    CategoryId: p.CategoryId,
                    Amount: Money.FromDecimal(p.Amount).ToApiString(),
                    OriginalAmount: p.OriginalAmount is decimal oa ? Money.FromDecimal(oa).ToApiString() : null,
                    OriginalCurrency: p.OriginalCurrency,
                    FxRate: p.FxRate is decimal fx ? fx.ToString("0.######", CultureInfo.InvariantCulture) : null,
                    Bucket: bucket,
                    Memo: p.Memo);
            })
            .ToList();

        return new EntryDto(
            Id: entry.Id,
            EntryDate: entry.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Kind: entry.Kind,
            Origin: entry.Origin,
            Description: entry.Description,
            Source: sourceLine is null ? null : new LineRefDto(sourceLine.AccountId, sourceLine.LineKey),
            DocumentId: entry.DocumentId,
            ReversesEntryId: entry.ReversesEntryId,
            Postings: postingDtos);
    }

    public static string EncodeDateIdCursor(DateOnly date, long id)
    {
        var raw = $"{date:yyyy-MM-dd}:{id}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    public static bool TryDecodeDateIdCursor(string? cursor, out DateOnly date, out long id)
    {
        date = default;
        id = 0;
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return false;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var sep = decoded.IndexOf(':', StringComparison.Ordinal);
            if (sep <= 0 || sep >= decoded.Length - 1)
            {
                return false;
            }

            return DateOnly.TryParseExact(
                    decoded.AsSpan(0, sep),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out date)
                && long.TryParse(decoded.AsSpan(sep + 1), NumberStyles.None, CultureInfo.InvariantCulture, out id)
                && id > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string EncodeOffsetCursor(int offset)
    {
        var raw = $"offset:{offset}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    public static bool TryDecodeOffsetCursor(string? cursor, out int offset)
    {
        offset = 0;
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return false;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            if (!decoded.StartsWith("offset:", StringComparison.Ordinal))
            {
                return false;
            }

            return int.TryParse(decoded.AsSpan("offset:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out offset)
                && offset >= 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
