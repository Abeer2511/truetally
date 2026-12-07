using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.OpenApi;
using Shouldly;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;

namespace TrueTally.Api.Tests.Contract;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task All_non_pending_operations_match_openapi_yaml_status_and_json_shapes()
    {
        var openApiPath = LocateOpenApiPath();
        var document = await OpenApiSchemaValidator.LoadContractDocumentAsync(openApiPath);

        var allOperations = EnumerateOperations(document).ToList();
        allOperations.ShouldNotBeEmpty();

        var allOperationIds = allOperations.Select(static o => o.Operation.OperationId!).ToHashSet(StringComparer.Ordinal);
        allOperationIds.Count.ShouldBe(allOperations.Count, "Duplicate operationId in openapi.yaml.");

        foreach (var pendingId in ContractPending.PendingOperationIds)
        {
            allOperationIds.ShouldContain(pendingId, $"ContractPending lists unknown operationId '{pendingId}'.");
        }

        await using var db = new TemporaryLocalDbDatabase();
        await db.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: db.ConnectionString);

        var samples = BuildOperationSamples(harness);

        foreach (var entry in allOperations)
        {
            var operationId = entry.Operation.OperationId!;
            if (ContractPending.PendingOperationIds.Contains(operationId))
            {
                samples.ContainsKey(operationId).ShouldBeFalse(
                    $"Operation '{operationId}' has a contract sample but is still listed in ContractPending.");
                continue;
            }

            samples.TryGetValue(operationId, out var probes).ShouldBeTrue(
                $"Implemented operation '{operationId}' ({entry.Method} {entry.Path}) has no contract test sample.");

            foreach (var probe in probes!)
            {
                using var response = await probe();
                var statusKey = ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);

                entry.Operation.Responses.ShouldNotBeNull();
                entry.Operation.Responses.TryGetValue(statusKey, out var responseSpec).ShouldBeTrue(
                    $"Operation '{operationId}' returned undocumented status {statusKey}.");

                var resolvedResponse = ResolveResponse(responseSpec!);
                if (resolvedResponse.Content is null || resolvedResponse.Content.Count == 0)
                {
                    (await response.Content.ReadAsByteArrayAsync()).Length.ShouldBe(0,
                        $"Operation '{operationId}' status {statusKey} declares empty body.");
                    continue;
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                mediaType.ShouldNotBeNull();
                resolvedResponse.Content.TryGetValue(mediaType, out var mediaTypeSpec).ShouldBeTrue(
                    $"Operation '{operationId}' status {statusKey} returned undocumented content-type '{mediaType}'.");

                var schema = mediaTypeSpec!.Schema;
                schema.ShouldNotBeNull();

                var jsonText = await response.Content.ReadAsStringAsync();
                using var jsonDoc = JsonDocument.Parse(jsonText);
                OpenApiSchemaValidator.AssertJsonMatchesSchema(
                    schema,
                    jsonDoc.RootElement,
                    $"$.{operationId}.{statusKey}");
            }
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Validator_fails_when_response_gains_an_undeclared_property_or_loses_a_required_one()
    {
        var document = await OpenApiSchemaValidator.LoadContractDocumentAsync(LocateOpenApiPath());

        var sessionOp = EnumerateOperations(document).Single(static o => o.Operation.OperationId == "getSession").Operation;
        var sessionSchema = ResolveResponse(sessionOp.Responses!["200"]!).Content!["application/json"].Schema!;

        using var validJson = JsonDocument.Parse("""{"unlocked":false,"idleExpiresAt":null,"lockedOutUntil":null}""");
        OpenApiSchemaValidator.ValidateJson(sessionSchema, validJson.RootElement).ShouldBeEmpty();

        using var extraPropJson = JsonDocument.Parse("""{"unlocked":false,"idleExpiresAt":null,"lockedOutUntil":null,"extra":1}""");
        var extraErrors = OpenApiSchemaValidator.ValidateJson(sessionSchema, extraPropJson.RootElement);
        extraErrors.ShouldContain(static e => e.Contains("undeclared property 'extra'", StringComparison.Ordinal));

        using var missingReqJson = JsonDocument.Parse("""{"unlocked":false,"idleExpiresAt":null}""");
        var missingErrors = OpenApiSchemaValidator.ValidateJson(sessionSchema, missingReqJson.RootElement);
        missingErrors.ShouldContain(static e => e.Contains("missing required property 'lockedOutUntil'", StringComparison.Ordinal));

        using var badNullJson = JsonDocument.Parse("""{"unlocked":null,"idleExpiresAt":null,"lockedOutUntil":null}""");
        var nullErrors = OpenApiSchemaValidator.ValidateJson(sessionSchema, badNullJson.RootElement);
        nullErrors.ShouldNotBeEmpty();
    }

    private static Dictionary<string, IReadOnlyList<Func<Task<HttpResponseMessage>>>> BuildOperationSamples(
        ApiTestHostHarness harness) => new(StringComparer.Ordinal)
    {
        ["getLiveness"] =
        [
            () => harness.Client.GetAsync("/api/health/live"),
        ],
        ["getSession"] =
        [
            () => harness.Client.GetAsync("/api/session"),
        ],
        ["unlock"] =
        [
            () => harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = "wrong-passphrase-for-contract" }),
            () => harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = "dev" }),
        ],
        ["lock"] =
        [
            () => harness.Client.PostAsync("/api/session/lock", content: null),
        ],
    };

    private static IOpenApiResponse ResolveResponse(IOpenApiResponse response) =>
        response is OpenApiResponseReference reference && reference.Target is not null
            ? reference.Target
            : response;

    private static IEnumerable<(string Path, HttpMethod Method, OpenApiOperation Operation)> EnumerateOperations(
        OpenApiDocument document)
    {
        foreach (var pathEntry in document.Paths)
        {
            if (pathEntry.Value.Operations is null)
            {
                continue;
            }

            foreach (var opEntry in pathEntry.Value.Operations)
            {
                yield return (pathEntry.Key, opEntry.Key, opEntry.Value);
            }
        }
    }

    private static string LocateOpenApiPath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "docs", "api", "openapi.yaml");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException("Could not locate docs/api/openapi.yaml from test output directory.");
    }
}
