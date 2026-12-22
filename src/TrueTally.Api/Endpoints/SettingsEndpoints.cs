using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Auth;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Llm;

namespace TrueTally.Api.Endpoints;

public sealed record Split503020Dto(
    [property: JsonPropertyName("need")] int Need,
    [property: JsonPropertyName("want")] int Want,
    [property: JsonPropertyName("savings")] int Savings);

public sealed record SettingsDto(
    [property: JsonPropertyName("split503020")] Split503020Dto Split503020,
    [property: JsonPropertyName("sessionIdleMinutes")] int SessionIdleMinutes,
    [property: JsonPropertyName("externalBackupPath")] string? ExternalBackupPath,
    [property: JsonPropertyName("llmModel")] string LlmModel = LlmGateway.DefaultModel,
    [property: JsonPropertyName("llmSoftWarningUsd")] string? LlmSoftWarningUsd = null,
    [property: JsonPropertyName("llmMaxInputTokensPerDoc")] int LlmMaxInputTokensPerDoc = LlmGateway.DefaultMaxInputTokensPerDoc,
    [property: JsonPropertyName("llmKbVectorStoreId")] string? LlmKbVectorStoreId = null,
    [property: JsonPropertyName("casparserPythonPath")] string? CasparserPythonPath = null);

public static class SettingsEndpoints
{
    public const string SplitKey = "analytics.split_50_30_20";
    public const string IdleMinutesKey = "session.idle_minutes";
    public const string ExternalBackupPathKey = "backup.external_path";
    public const string CasparserPythonPathKey = "casparser.python_path";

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
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                var root = doc.RootElement;
                var now = timeProvider.GetUtcNow();
                var idleChanged = false;
                var changedKeys = new List<string>();
                var current = await ReadSettingsAsync(db, context.RequestAborted).ConfigureAwait(false);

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
                        return ApiMessages.ValidationProblem("Need, Want, and Savings percentages must be whole numbers between 0 and 100 that add up to 100.");
                    }

                    var newSplit = new Split503020Dto(need, want, savings);
                    if (newSplit != current.Split503020)
                    {
                        changedKeys.Add("split503020");
                    }

                    var serialized = JsonSerializer.Serialize(newSplit);
                    await UpsertSettingAsync(db, SplitKey, serialized, now, context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("sessionIdleMinutes", out var idleEl))
                {
                    if (!TryGetInt32Value(idleEl, out var idleMinutes)
                        || idleMinutes is < DatabaseIdleTimeoutProvider.MinIdleMinutes or > DatabaseIdleTimeoutProvider.MaxIdleMinutes)
                    {
                        return ApiMessages.ValidationProblem("Auto-lock timeout must be a whole number between 5 and 240 minutes.");
                    }

                    if (idleMinutes != current.SessionIdleMinutes)
                    {
                        changedKeys.Add("sessionIdleMinutes");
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
                            return ApiMessages.ValidationProblem("Backup mirror folder path must be between 1 and 400 characters (or left blank).");
                        }
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Backup mirror folder path must be text or left blank.");
                    }

                    if (!string.Equals(externalPath, current.ExternalBackupPath, StringComparison.Ordinal))
                    {
                        changedKeys.Add("externalBackupPath");
                    }

                    await UpsertSettingAsync(
                        db,
                        ExternalBackupPathKey,
                        JsonSerializer.Serialize(externalPath),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("llmModel", out var modelEl))
                {
                    if (modelEl.ValueKind != JsonValueKind.String)
                    {
                        return ApiMessages.ValidationProblem("Model identifier must be a non-empty string up to 60 characters.");
                    }

                    var llmModel = modelEl.GetString()?.Trim();
                    if (string.IsNullOrEmpty(llmModel) || llmModel.Length > 60 || llmModel.Any(char.IsWhiteSpace))
                    {
                        return ApiMessages.ValidationProblem("Model identifier must be 1 to 60 characters with no spaces.");
                    }

                    if (!string.Equals(llmModel, current.LlmModel, StringComparison.Ordinal))
                    {
                        changedKeys.Add("llmModel");
                    }

                    await UpsertSettingAsync(
                        db,
                        LlmGateway.ModelSettingKey,
                        JsonSerializer.Serialize(llmModel),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("llmSoftWarningUsd", out var warnEl))
                {
                    string? softWarn;
                    if (warnEl.ValueKind == JsonValueKind.Null)
                    {
                        softWarn = null;
                    }
                    else if (warnEl.ValueKind == JsonValueKind.String
                        && Money.TryParse(warnEl.GetString(), out var warnMoney)
                        && !warnMoney.IsNegative)
                    {
                        softWarn = warnMoney.ToApiString();
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Soft AI cost warning must be a non-negative two-decimal USD string (for example 2.00) or null.");
                    }

                    if (!string.Equals(softWarn, current.LlmSoftWarningUsd, StringComparison.Ordinal))
                    {
                        changedKeys.Add("llmSoftWarningUsd");
                    }

                    await UpsertSettingAsync(
                        db,
                        LlmGateway.SoftWarningUsdSettingKey,
                        JsonSerializer.Serialize(softWarn),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("llmMaxInputTokensPerDoc", out var maxTokensEl))
                {
                    if (!TryGetInt32Value(maxTokensEl, out var maxTokens)
                        || maxTokens is < 1_000 or > 500_000)
                    {
                        return ApiMessages.ValidationProblem("Per-document input token limit must be a whole number between 1,000 and 500,000.");
                    }

                    if (maxTokens != current.LlmMaxInputTokensPerDoc)
                    {
                        changedKeys.Add("llmMaxInputTokensPerDoc");
                    }

                    await UpsertSettingAsync(
                        db,
                        LlmGateway.MaxInputTokensSettingKey,
                        JsonSerializer.Serialize(maxTokens),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("llmKbVectorStoreId", out var kbVsEl))
                {
                    string? kbVectorStoreId;
                    if (kbVsEl.ValueKind == JsonValueKind.Null)
                    {
                        kbVectorStoreId = null;
                    }
                    else if (kbVsEl.ValueKind == JsonValueKind.String)
                    {
                        kbVectorStoreId = kbVsEl.GetString()?.Trim();
                        if (string.IsNullOrEmpty(kbVectorStoreId))
                        {
                            kbVectorStoreId = null;
                        }
                        else if (kbVectorStoreId.Length > 100
                            || kbVectorStoreId.Any(char.IsWhiteSpace)
                            || !kbVectorStoreId.StartsWith("vs_", StringComparison.Ordinal))
                        {
                            return ApiMessages.ValidationProblem("OpenAI Vector Store ID must start with vs_ and contain no spaces (up to 100 characters), or be left blank.");
                        }
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("OpenAI Vector Store ID must be text starting with vs_ or left blank.");
                    }

                    if (!string.Equals(kbVectorStoreId, current.LlmKbVectorStoreId, StringComparison.Ordinal))
                    {
                        changedKeys.Add("llmKbVectorStoreId");
                    }

                    await UpsertSettingAsync(
                        db,
                        LlmGateway.KbVectorStoreIdSettingKey,
                        JsonSerializer.Serialize(kbVectorStoreId),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                if (root.TryGetProperty("casparserPythonPath", out var pyEl))
                {
                    string? pythonPath;
                    if (pyEl.ValueKind == JsonValueKind.Null)
                    {
                        pythonPath = null;
                    }
                    else if (pyEl.ValueKind == JsonValueKind.String)
                    {
                        pythonPath = pyEl.GetString()?.Trim();
                        if (string.IsNullOrEmpty(pythonPath) || pythonPath.Length > 400)
                        {
                            return ApiMessages.ValidationProblem("Python executable path must be between 1 and 400 characters (or null).");
                        }
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Python executable path must be text or null.");
                    }

                    if (!string.Equals(pythonPath, current.CasparserPythonPath, StringComparison.Ordinal))
                    {
                        changedKeys.Add("casparserPythonPath");
                    }

                    await UpsertSettingAsync(
                        db,
                        CasparserPythonPathKey,
                        JsonSerializer.Serialize(pythonPath),
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

                if (idleChanged)
                {
                    idleTimeoutProvider.InvalidateCache();
                }

                if (changedKeys.Count > 0)
                {
                    // D-063: log changed setting key names only, never their values (e.g. file paths or thresholds).
                    logger.Information(
                        "Event {EventCode} keys {SettingKeys}",
                        LogEvents.SettingsUpdated,
                        string.Join(",", changedKeys));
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
            .Where(static s =>
                s.Key == SplitKey
                || s.Key == IdleMinutesKey
                || s.Key == ExternalBackupPathKey
                || s.Key == LlmGateway.ModelSettingKey
                || s.Key == LlmGateway.SoftWarningUsdSettingKey
                || s.Key == LlmGateway.MaxInputTokensSettingKey
                || s.Key == LlmGateway.KbVectorStoreIdSettingKey
                || s.Key == CasparserPythonPathKey)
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

        var llmModel = rows.TryGetValue(LlmGateway.ModelSettingKey, out var modelJson)
            ? JsonSerializer.Deserialize<string?>(modelJson) ?? LlmGateway.DefaultModel
            : LlmGateway.DefaultModel;

        string? softWarningUsd = rows.TryGetValue(LlmGateway.SoftWarningUsdSettingKey, out var warnJson)
            ? JsonSerializer.Deserialize<string?>(warnJson)
            : null;

        var maxInputTokens = rows.TryGetValue(LlmGateway.MaxInputTokensSettingKey, out var maxTokJson)
            ? JsonSerializer.Deserialize<int>(maxTokJson)
            : LlmGateway.DefaultMaxInputTokensPerDoc;

        string? kbVectorStoreId = rows.TryGetValue(LlmGateway.KbVectorStoreIdSettingKey, out var kbVsJson)
            ? JsonSerializer.Deserialize<string?>(kbVsJson)
            : null;

        string? pythonPath = rows.TryGetValue(CasparserPythonPathKey, out var pyJson)
            ? JsonSerializer.Deserialize<string?>(pyJson)
            : null;

        return new SettingsDto(split, idleMinutes, externalPath, llmModel, softWarningUsd, maxInputTokens, kbVectorStoreId, pythonPath);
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
