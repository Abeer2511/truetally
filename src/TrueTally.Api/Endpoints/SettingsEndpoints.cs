using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Auth;
using TrueTally.Api.Http;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record Split503020Dto(
    [property: JsonPropertyName("need")] int Need,
    [property: JsonPropertyName("want")] int Want,
    [property: JsonPropertyName("savings")] int Savings);

public sealed record SettingsDto(
    [property: JsonPropertyName("split503020")] Split503020Dto Split503020,
    [property: JsonPropertyName("sessionIdleMinutes")] int SessionIdleMinutes,
    [property: JsonPropertyName("externalBackupPath")] string? ExternalBackupPath);

public static class SettingsEndpoints
{
    public const string SplitKey = "analytics.split_50_30_20";
    public const string IdleMinutesKey = "session.idle_minutes";
    public const string ExternalBackupPathKey = "backup.external_path";

    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/settings", async (
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var dto = await ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            return Results.Ok(dto);
        });

        endpoints.MapPatch("/api/settings", async (
            HttpContext context,
            TrueTallyDbContext db,
            DatabaseIdleTimeoutProvider idleTimeoutProvider,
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
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    code: "validation_failed",
                    title: "Validation failed",
                    detail: "Request body must be valid JSON.");
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        code: "validation_failed",
                        title: "Validation failed",
                        detail: "Settings patch must be a JSON object.");
                }

                var root = doc.RootElement;
                var now = timeProvider.GetUtcNow();
                var idleChanged = false;

                if (root.TryGetProperty("split503020", out var splitEl))
                {
                    if (splitEl.ValueKind != JsonValueKind.Object
                        || !TryGetInt32Property(splitEl, "need", out var need)
                        || !TryGetInt32Property(splitEl, "want", out var want)
                        || !TryGetInt32Property(splitEl, "savings", out var savings)
                        || need is < 0 or > 100
                        || want is < 0 or > 100
                        || savings is < 0 or > 100
                        || need + want + savings != 100)
                    {
                        return TrueTallyProblem.Result(
                            StatusCodes.Status400BadRequest,
                            code: "validation_failed",
                            title: "Validation failed",
                            detail: "split503020 must contain integers need, want, savings from 0 to 100 summing to 100.");
                    }

                    var serialized = JsonSerializer.Serialize(new Split503020Dto(need, want, savings));
                    await UpsertSettingAsync(db, SplitKey, serialized, now, context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("sessionIdleMinutes", out var idleEl))
                {
                    if (!TryGetInt32Value(idleEl, out var idleMinutes)
                        || idleMinutes is < DatabaseIdleTimeoutProvider.MinIdleMinutes or > DatabaseIdleTimeoutProvider.MaxIdleMinutes)
                    {
                        return TrueTallyProblem.Result(
                            StatusCodes.Status400BadRequest,
                            code: "validation_failed",
                            title: "Validation failed",
                            detail: "sessionIdleMinutes must be an integer between 5 and 240.");
                    }

                    await UpsertSettingAsync(
                        db,
                        IdleMinutesKey,
                        JsonSerializer.Serialize(idleMinutes),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                    idleChanged = true;
                }

                if (root.TryGetProperty("externalBackupPath", out var extEl))
                {
                    string? externalPath;
                    if (extEl.ValueKind == JsonValueKind.Null)
                    {
                        externalPath = null;
                    }
                    else if (extEl.ValueKind == JsonValueKind.String)
                    {
                        externalPath = extEl.GetString()?.Trim();
                        if (string.IsNullOrEmpty(externalPath) || externalPath.Length > 400)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status400BadRequest,
                                code: "validation_failed",
                                title: "Validation failed",
                                detail: "externalBackupPath cannot be empty or longer than 400 characters.");
                        }
                    }
                    else
                    {
                        return TrueTallyProblem.Result(
                            StatusCodes.Status400BadRequest,
                            code: "validation_failed",
                            title: "Validation failed",
                            detail: "externalBackupPath must be a string or null.");
                    }

                    await UpsertSettingAsync(
                        db,
                        ExternalBackupPathKey,
                        JsonSerializer.Serialize(externalPath),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

                if (idleChanged)
                {
                    idleTimeoutProvider.InvalidateCache();
                }

                var updated = await ReadSettingsAsync(db, context.RequestAborted).ConfigureAwait(false);
                return Results.Ok(updated);
            }
        });

        return endpoints;
    }

    public static async Task<SettingsDto> ReadSettingsAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var rows = await db.Settings
            .AsNoTracking()
            .Where(static s => s.Key == SplitKey || s.Key == IdleMinutesKey || s.Key == ExternalBackupPathKey)
            .ToDictionaryAsync(static s => s.Key, static s => s.ValueJson, cancellationToken)
            .ConfigureAwait(false);

        var split = rows.TryGetValue(SplitKey, out var splitJson)
            ? JsonSerializer.Deserialize<Split503020Dto>(splitJson) ?? new Split503020Dto(50, 30, 20)
            : new Split503020Dto(50, 30, 20);

        var idleMinutes = rows.TryGetValue(IdleMinutesKey, out var idleJson)
            ? JsonSerializer.Deserialize<int>(idleJson)
            : DatabaseIdleTimeoutProvider.DefaultIdleMinutes;

        string? externalPath = rows.TryGetValue(ExternalBackupPathKey, out var extJson)
            ? JsonSerializer.Deserialize<string?>(extJson)
            : null;

        return new SettingsDto(split, idleMinutes, externalPath);
    }

    private static async Task UpsertSettingAsync(
        TrueTallyDbContext db,
        string key,
        string valueJson,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var existing = await db.Settings
            .FirstOrDefaultAsync(s => s.Key == key, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = key,
                ValueJson = valueJson,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            existing.ValueJson = valueJson;
            existing.UpdatedAt = now;
        }
    }

    private static bool TryGetInt32Property(JsonElement obj, string propertyName, out int value)
    {
        if (obj.TryGetProperty(propertyName, out var el) && TryGetInt32Value(el, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryGetInt32Value(JsonElement element, out int value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }
}
