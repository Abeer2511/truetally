using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Reader;
using Microsoft.OpenApi.YamlReader;

namespace TrueTally.Api.Tests.Contract;

public static class OpenApiSchemaValidator
{
    public static async Task<OpenApiDocument> LoadContractDocumentAsync(string openApiYamlPath)
    {
        var settings = new OpenApiReaderSettings();
        settings.AddYamlReader();

        await using var stream = File.OpenRead(openApiYamlPath);
        var result = await OpenApiDocument.LoadAsync(stream, OpenApiConstants.Yaml, settings);

        if (result.Diagnostic is { Errors.Count: > 0 } diagnostic)
        {
            var errors = string.Join("; ", diagnostic.Errors.Select(e => $"{e.Pointer}: {e.Message}"));
            throw new InvalidOperationException($"OpenAPI YAML failed validation: {errors}");
        }

        return result.Document ?? throw new InvalidOperationException("Failed to load OpenAPI document.");
    }

    public static IReadOnlyList<string> ValidateJson(
        IOpenApiSchema schema,
        JsonElement element,
        string path = "$")
    {
        var errors = new List<string>();
        ValidateInternal(schema, element, path, errors);
        return errors;
    }

    public static void AssertJsonMatchesSchema(IOpenApiSchema schema, JsonElement element, string contextPath = "$")
    {
        var errors = ValidateJson(schema, element, contextPath);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"JSON failed OpenAPI schema check at {contextPath}:{Environment.NewLine}" +
                string.Join(Environment.NewLine, errors));
        }
    }

    private static IOpenApiSchema Unwrap(IOpenApiSchema schema)
    {
        var current = schema;
        var hops = 0;
        while (current is OpenApiSchemaReference reference && reference.Target is not null && hops++ < 32)
        {
            current = reference.Target;
        }

        return current;
    }

    private static void ValidateInternal(
        IOpenApiSchema rawSchema,
        JsonElement element,
        string path,
        List<string> errors)
    {
        var schema = Unwrap(rawSchema);

        if (schema.AllOf is { Count: > 0 } allOf)
        {
            var mergedDeclaredProps = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
            var mergedRequired = new HashSet<string>(StringComparer.Ordinal);
            IOpenApiSchema? mergedAdditionalProps = null;

            foreach (var sub in allOf)
            {
                var unwrappedSub = Unwrap(sub);
                CollectObjectConstraints(unwrappedSub, mergedDeclaredProps, mergedRequired, ref mergedAdditionalProps);
                ValidateWithoutObjectClosure(unwrappedSub, element, path, errors);
            }

            if (schema.Type is null || schema.Type.Value.HasFlag(JsonSchemaType.Object))
            {
                CollectObjectConstraints(schema, mergedDeclaredProps, mergedRequired, ref mergedAdditionalProps);
                if (element.ValueKind == JsonValueKind.Object)
                {
                    ValidateObjectProperties(
                        element,
                        path,
                        mergedDeclaredProps,
                        mergedRequired,
                        mergedAdditionalProps,
                        errors);
                }
            }

            return;
        }

        if (schema.OneOf is { Count: > 0 } oneOf)
        {
            var matchCount = 0;
            foreach (var option in oneOf)
            {
                var subErrors = ValidateJson(option, element, path);
                if (subErrors.Count == 0)
                {
                    matchCount++;
                }
            }

            if (matchCount != 1)
            {
                errors.Add($"{path}: expected to match exactly 1 oneOf branch, matched {matchCount}.");
            }

            return;
        }

        if (schema.AnyOf is { Count: > 0 } anyOf)
        {
            var matched = anyOf.Any(option => ValidateJson(option, element, path).Count == 0);
            if (!matched)
            {
                errors.Add($"{path}: did not match any branch of anyOf.");
            }

            return;
        }

        ValidateWithoutObjectClosure(schema, element, path, errors);

        if (element.ValueKind == JsonValueKind.Object)
        {
            var declared = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
            var required = new HashSet<string>(StringComparer.Ordinal);
            IOpenApiSchema? additional = null;
            CollectObjectConstraints(schema, declared, required, ref additional);

            ValidateObjectProperties(element, path, declared, required, additional, errors);
        }
    }

    private static void ValidateWithoutObjectClosure(
        IOpenApiSchema schema,
        JsonElement element,
        string path,
        List<string> errors)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            if (schema.Type is { } t)
            {
                if (!t.HasFlag(JsonSchemaType.Null))
                {
                    errors.Add($"{path}: null is not allowed for schema type '{t}'.");
                }
            }
            else if (schema.Enum is { Count: > 0 } enumValues && !EnumContainsNull(enumValues))
            {
                errors.Add($"{path}: null is not allowed by enum.");
            }

            return;
        }

        if (schema.Type is { } expectedType)
        {
            if (expectedType == JsonSchemaType.Null)
            {
                errors.Add($"{path}: expected 'null' but got {element.ValueKind} ({element.GetRawText()}).");
                return;
            }

            var nonNullType = expectedType & ~JsonSchemaType.Null;
            if (!MatchesType(nonNullType, element))
            {
                errors.Add($"{path}: expected type '{nonNullType}' but got {element.ValueKind} ({element.GetRawText()}).");
                return;
            }
        }

        if (!string.IsNullOrEmpty(schema.Const))
        {
            var actualValue = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
            if (!string.Equals(actualValue, schema.Const, StringComparison.Ordinal))
            {
                errors.Add($"{path}: expected const '{schema.Const}' but got '{actualValue}'.");
            }
        }

        if (schema.Enum is { Count: > 0 } enumList && !EnumContainsElement(enumList, element))
        {
            errors.Add($"{path}: value '{element.GetRawText()}' is not in declared enum.");
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                ValidateString(schema, element.GetString()!, path, errors);
                break;

            case JsonValueKind.Number:
                ValidateNumber(schema, element, path, errors);
                break;

            case JsonValueKind.Array:
                ValidateArray(schema, element, path, errors);
                break;
        }
    }

    private static void CollectObjectConstraints(
        IOpenApiSchema schema,
        Dictionary<string, IOpenApiSchema> declaredProps,
        HashSet<string> requiredProps,
        ref IOpenApiSchema? additionalProps)
    {
        if (schema.Properties is not null)
        {
            foreach (var kvp in schema.Properties)
            {
                declaredProps[kvp.Key] = kvp.Value;
            }
        }

        if (schema.Required is not null)
        {
            foreach (var req in schema.Required)
            {
                requiredProps.Add(req);
            }
        }

        if (schema.AdditionalProperties is not null)
        {
            additionalProps = schema.AdditionalProperties;
        }
    }

    private static void ValidateObjectProperties(
        JsonElement element,
        string path,
        Dictionary<string, IOpenApiSchema> declaredProps,
        HashSet<string> requiredProps,
        IOpenApiSchema? additionalProps,
        List<string> errors)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prop in element.EnumerateObject())
        {
            present.Add(prop.Name);

            if (declaredProps.TryGetValue(prop.Name, out var propSchema))
            {
                ValidateInternal(propSchema, prop.Value, $"{path}.{prop.Name}", errors);
            }
            else if (additionalProps is not null)
            {
                ValidateInternal(additionalProps, prop.Value, $"{path}.{prop.Name}", errors);
            }
            else
            {
                errors.Add($"{path}: undeclared property '{prop.Name}'.");
            }
        }

        foreach (var req in requiredProps)
        {
            if (!present.Contains(req))
            {
                errors.Add($"{path}: missing required property '{req}'.");
            }
        }
    }

    private static void ValidateString(IOpenApiSchema schema, string value, string path, List<string> errors)
    {
        if (schema.MinLength is int minLen && value.Length < minLen)
        {
            errors.Add($"{path}: string length {value.Length} < minLength {minLen}.");
        }

        if (schema.MaxLength is int maxLen && value.Length > maxLen)
        {
            errors.Add($"{path}: string length {value.Length} > maxLength {maxLen}.");
        }

        if (!string.IsNullOrEmpty(schema.Pattern)
            && !Regex.IsMatch(value, schema.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
        {
            errors.Add($"{path}: string '{value}' does not match pattern '{schema.Pattern}'.");
        }

        switch (schema.Format)
        {
            case "date":
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    errors.Add($"{path}: string '{value}' is not a valid ISO yyyy-MM-dd date.");
                }

                break;

            case "date-time":
                if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
                {
                    errors.Add($"{path}: string '{value}' is not a valid ISO 8601 date-time.");
                }

                break;
        }
    }

    private static void ValidateNumber(IOpenApiSchema schema, JsonElement element, string path, List<string> errors)
    {
        if (!element.TryGetDecimal(out var dec))
        {
            return;
        }

        if (!string.IsNullOrEmpty(schema.Minimum)
            && decimal.TryParse(schema.Minimum, NumberStyles.Any, CultureInfo.InvariantCulture, out var min)
            && dec < min)
        {
            errors.Add($"{path}: value {dec} < minimum {min}.");
        }

        if (!string.IsNullOrEmpty(schema.Maximum)
            && decimal.TryParse(schema.Maximum, NumberStyles.Any, CultureInfo.InvariantCulture, out var max)
            && dec > max)
        {
            errors.Add($"{path}: value {dec} > maximum {max}.");
        }
    }

    private static void ValidateArray(IOpenApiSchema schema, JsonElement element, string path, List<string> errors)
    {
        var count = element.GetArrayLength();
        if (schema.MinItems is int minItems && count < minItems)
        {
            errors.Add($"{path}: array count {count} < minItems {minItems}.");
        }

        if (schema.MaxItems is int maxItems && count > maxItems)
        {
            errors.Add($"{path}: array count {count} > maxItems {maxItems}.");
        }

        if (schema.Items is not null)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                ValidateInternal(schema.Items, item, $"{path}[{index}]", errors);
                index++;
            }
        }
    }

    private static bool MatchesType(JsonSchemaType expectedType, JsonElement element) => expectedType switch
    {
        JsonSchemaType.Object => element.ValueKind == JsonValueKind.Object,
        JsonSchemaType.Array => element.ValueKind == JsonValueKind.Array,
        JsonSchemaType.String => element.ValueKind == JsonValueKind.String,
        JsonSchemaType.Boolean => element.ValueKind is JsonValueKind.True or JsonValueKind.False,
        JsonSchemaType.Integer => element.ValueKind == JsonValueKind.Number && IsIntegerJsonNumber(element),
        JsonSchemaType.Number => element.ValueKind == JsonValueKind.Number,
        _ => true,
    };

    private static bool IsIntegerJsonNumber(JsonElement element) =>
        element.TryGetInt64(out _) || (element.TryGetDecimal(out var dec) && decimal.Truncate(dec) == dec);

    private static bool EnumContainsNull(IList<JsonNode> enumValues) =>
        enumValues.Any(static node => node is null || node.GetValueKind() == JsonValueKind.Null);

    private static bool EnumContainsElement(IList<JsonNode> enumValues, JsonElement element)
    {
        var raw = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
        foreach (var node in enumValues)
        {
            if (node is null)
            {
                continue;
            }

            if (node is JsonValue jsonValue)
            {
                if (jsonValue.TryGetValue<string>(out var strVal))
                {
                    if (element.ValueKind == JsonValueKind.String && string.Equals(strVal, raw, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                else if (string.Equals(node.ToJsonString(), element.GetRawText(), StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
