using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record CategoryDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("parentId")] int? ParentId,
    [property: JsonPropertyName("defaultBucket")] string DefaultBucket,
    [property: JsonPropertyName("isSystem")] bool IsSystem,
    [property: JsonPropertyName("archived")] bool Archived);

public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/categories", async (
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var categories = await db.Categories
                .AsNoTracking()
                .OrderBy(static c => c.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(categories.Select(ToDto).ToList());
        });

        endpoints.MapPost("/api/categories", async (
            HttpContext context,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Category input must be a JSON object.");
                }

                if (!root.TryGetProperty("kind", out var kindEl)
                    || kindEl.ValueKind != JsonValueKind.String
                    || kindEl.GetString() is not { } kind
                    || kind is not (CategoryKinds.Income or CategoryKinds.Expense))
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "kind must be 'income' or 'expense'.");
                }

                if (!root.TryGetProperty("name", out var nameEl)
                    || nameEl.ValueKind != JsonValueKind.String
                    || nameEl.GetString()?.Trim() is not { } name
                    || name.Length is < 1 or > 60)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "name must be 1 to 60 characters.");
                }

                if (!root.TryGetProperty("defaultBucket", out var bucketEl)
                    || bucketEl.ValueKind != JsonValueKind.String
                    || bucketEl.GetString() is not { } defaultBucket
                    || !Buckets.All.Contains(defaultBucket))
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "defaultBucket must be need, want, or none.");
                }

                if (kind == CategoryKinds.Income && defaultBucket != Buckets.None)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Income categories must have defaultBucket 'none'.");
                }

                int? parentId = null;
                if (root.TryGetProperty("parentId", out var parentEl) && parentEl.ValueKind != JsonValueKind.Null)
                {
                    if (parentEl.ValueKind != JsonValueKind.Number || !parentEl.TryGetInt32(out var pid))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "parentId must be an integer.");
                    }

                    var parent = await db.Categories
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == pid, context.RequestAborted)
                        .ConfigureAwait(false);

                    if (parent is null
                        || parent.Kind != kind
                        || parent.ParentId is not null)
                    {
                        return TrueTallyProblem.Result(
                            StatusCodes.Status400BadRequest,
                            "validation_failed",
                            "Validation failed",
                            "parentId must reference a top-level category of the same kind.");
                    }

                    parentId = pid;
                }

                var duplicate = await db.Categories
                    .AsNoTracking()
                    .AnyAsync(c => c.Name == name, context.RequestAborted)
                    .ConfigureAwait(false);

                if (duplicate)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status409Conflict, "conflict", "Category already exists");
                }

                var now = timeProvider.GetUtcNow();
                var entity = new CategoryEntity
                {
                    Kind = kind,
                    Name = name,
                    ParentId = parentId,
                    DefaultBucket = defaultBucket,
                    IsSystem = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                db.Categories.Add(entity);
                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

                logger.Information("Event {EventCode} category {CategoryId}", LogEvents.CategoryUpdated, entity.Id);
                return Results.Created($"/api/categories/{entity.Id}", ToDto(entity));
            }
        });

        endpoints.MapPatch("/api/categories/{categoryId:int}", async (
            int categoryId,
            HttpContext context,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider) =>
        {
            var category = await db.Categories
                .FirstOrDefaultAsync(c => c.Id == categoryId, context.RequestAborted)
                .ConfigureAwait(false);

            if (category is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Category not found");
            }

            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Patch body must be a JSON object.");
                }

                var now = timeProvider.GetUtcNow();
                var oldBucket = category.DefaultBucket;
                string? appliesFromText = null;
                var bucketChanged = false;

                if (root.TryGetProperty("name", out var nameEl))
                {
                    if (nameEl.ValueKind != JsonValueKind.String
                        || nameEl.GetString()?.Trim() is not { } newName
                        || newName.Length is < 1 or > 60)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "name must be 1 to 60 characters.");
                    }

                    if (!string.Equals(newName, category.Name, StringComparison.Ordinal))
                    {
                        if (category.IsSystem)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "System categories cannot be renamed.");
                        }

                        var duplicate = await db.Categories
                            .AsNoTracking()
                            .AnyAsync(c => c.Id != category.Id && c.Name == newName, context.RequestAborted)
                            .ConfigureAwait(false);

                        if (duplicate)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Category name already exists.");
                        }

                        category.Name = newName;
                    }
                }

                if (root.TryGetProperty("archived", out var archivedEl))
                {
                    if (archivedEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "archived must be boolean.");
                    }

                    var archive = archivedEl.GetBoolean();
                    if (archive && category.IsSystem)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "System categories cannot be archived.");
                    }

                    category.ArchivedAt = archive ? (category.ArchivedAt ?? now) : null;
                }

                if (root.TryGetProperty("defaultBucket", out var bucketEl))
                {
                    if (bucketEl.ValueKind != JsonValueKind.String
                        || bucketEl.GetString() is not { } newBucket
                        || !Buckets.All.Contains(newBucket))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "defaultBucket must be need, want, or none.");
                    }

                    if (category.Kind != CategoryKinds.Expense && newBucket != Buckets.None)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Only expense categories can use need or want.");
                    }

                    if (!string.Equals(newBucket, category.DefaultBucket, StringComparison.Ordinal))
                    {
                        if (!root.TryGetProperty("appliesFrom", out var appliesEl))
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status400BadRequest,
                                "validation_failed",
                                "Validation failed",
                                "appliesFrom is required when changing defaultBucket (D-060).");
                        }

                        if (appliesEl.ValueKind == JsonValueKind.Null)
                        {
                            appliesFromText = null;
                        }
                        else if (appliesEl.ValueKind == JsonValueKind.String
                            && appliesEl.GetString() is { } dateStr
                            && DateOnly.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                        {
                            appliesFromText = dateStr;
                        }
                        else
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status400BadRequest,
                                "validation_failed",
                                "Validation failed",
                                "appliesFrom must be null or a YYYY-MM-DD date.");
                        }

                        category.DefaultBucket = newBucket;
                        bucketChanged = true;
                    }
                }

                category.UpdatedAt = now;

                if (bucketChanged)
                {
                    db.AuditLog.Add(new AuditLogEntity
                    {
                        At = now,
                        Actor = AuditActors.Owner,
                        Action = "category.bucket_update",
                        SubjectTable = "categories",
                        SubjectId = category.Id.ToString(CultureInfo.InvariantCulture),
                        BeforeJson = JsonSerializer.Serialize(new { defaultBucket = oldBucket }),
                        AfterJson = JsonSerializer.Serialize(new { defaultBucket = category.DefaultBucket, appliesFrom = appliesFromText }),
                        CreatedAt = now,
                    });
                }

                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

                logger.Information("Event {EventCode} category {CategoryId}", LogEvents.CategoryUpdated, category.Id);
                return Results.Ok(ToDto(category));
            }
        });

        return endpoints;
    }

    private static CategoryDto ToDto(CategoryEntity c) => new(
        Id: c.Id,
        Kind: c.Kind,
        Name: c.Name,
        ParentId: c.ParentId,
        DefaultBucket: c.DefaultBucket,
        IsSystem: c.IsSystem,
        Archived: c.ArchivedAt is not null);
}
