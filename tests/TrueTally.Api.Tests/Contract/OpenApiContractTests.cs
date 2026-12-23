using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Shouldly;
using TrueTally.Api.Documents;
using TrueTally.Api.Tests.Documents;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Jobs;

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
        ApiTestHostHarness harness)
    {
        int? createdAccountId = null;
        int? createdCategoryId = null;
        int? uploadedDocumentId = null;
        string? committedLineKey = null;
        long? derivedEntryId = null;
        int? createdCounterpartyId = null;
        int? createdRuleId = null;
        int? secondAccountId = null;
        string? secondLineKey = null;
        int? createdTransferId = null;
        int? suggestedTransferId = null;
        int? startedSessionId = null;
        int? extractionReviewId = null;
        int? createdFixedDepositId = null;
        int? createdPolicyId = null;
        int? loanAccountId = null;
        int? createdLoanId = null;

        return new(StringComparer.Ordinal)
        {
            ["getLiveness"] =
            [
                () => harness.Client.GetAsync("/api/health/live"),
            ],
            ["getHealth"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/health");
                },
            ],
            ["getDiagnosticBundle"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/diagnostics/bundle");
                },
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
            ["getSettings"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/settings");
                },
            ],
            ["updateSettings"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync("/api/settings", new
                    {
                        split503020 = new { need = 50, want = 30, savings = 20 },
                        sessionIdleMinutes = 30,
                    });
                },
            ],
            ["createAccount"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/accounts", new
                    {
                        kind = "savings",
                        name = "Contract Test Bank",
                        institution = "sbi",
                        maskedIdentifier = "1234",
                        openingDate = "2026-01-01",
                        openingBalance = "1000.00",
                    });
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdAccountId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["listAccounts"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/accounts");
                },
            ],
            ["getAccount"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    if (createdAccountId is null)
                    {
                        using var create = await harness.Client.PostAsJsonAsync("/api/accounts", new
                        {
                            kind = "cash",
                            name = "Contract Lookup Wallet",
                            institution = "self",
                            openingDate = "2026-01-01",
                            openingBalance = "100.00",
                        });
                        using var doc = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
                        createdAccountId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return await harness.Client.GetAsync($"/api/accounts/{createdAccountId}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/accounts/999999");
                },
            ],
            ["updateAccount"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    createdAccountId.ShouldNotBeNull();
                    return await harness.Client.PatchAsJsonAsync($"/api/accounts/{createdAccountId}", new
                    {
                        openingBalance = "1500.00",
                    });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    createdAccountId.ShouldNotBeNull();
                    return await harness.Client.PatchAsJsonAsync($"/api/accounts/{createdAccountId}", new
                    {
                        archived = true,
                    });
                },
            ],
            ["deleteAccount"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    using var tempResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
                    {
                        kind = "cash",
                        name = "Contract Temp Delete",
                        institution = "self",
                        openingDate = "2026-01-01",
                        openingBalance = "250.00",
                    });
                    tempResp.EnsureSuccessStatusCode();
                    using var tempDoc = JsonDocument.Parse(await tempResp.Content.ReadAsStringAsync());
                    var tempId = tempDoc.RootElement.GetProperty("id").GetInt32();
                    return await harness.Client.DeleteAsync($"/api/accounts/{tempId}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync("/api/accounts/999999");
                },
            ],
            ["listCategories"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/categories");
                },
            ],
            ["createCategory"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/categories", new
                    {
                        kind = "expense",
                        name = "Contract Category",
                        defaultBucket = "need",
                    });
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdCategoryId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["updateCategory"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    if (createdCategoryId is null)
                    {
                        using var create = await harness.Client.PostAsJsonAsync("/api/categories", new
                        {
                            kind = "expense",
                            name = "Contract Patch Category",
                            defaultBucket = "need",
                        });
                        using var doc = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
                        createdCategoryId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return await harness.Client.PatchAsJsonAsync($"/api/categories/{createdCategoryId}", new
                    {
                        defaultBucket = "want",
                        appliesFrom = (string?)null,
                    });
                },
            ],
            ["listJobs"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/jobs");
                },
            ],
            ["getJob"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var jobStore = harness.Services.GetRequiredService<IJobStore>();
                    var jobId = await jobStore.EnqueueAsync(JobKinds.Backup, null, DateTimeOffset.UtcNow, CancellationToken.None);
                    return await harness.Client.GetAsync($"/api/jobs/{jobId}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/jobs/999999");
                },
            ],
            ["retryJob"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var jobStore = harness.Services.GetRequiredService<IJobStore>();
                    var jobId = await jobStore.EnqueueAsync(JobKinds.Backup, null, DateTimeOffset.UtcNow, CancellationToken.None);
                    await jobStore.MarkFailedAsync(jobId, "test_error", null, DateTimeOffset.UtcNow, CancellationToken.None);
                    return await harness.Client.PostAsync($"/api/jobs/{jobId}/retry", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    var jobStore = harness.Services.GetRequiredService<IJobStore>();
                    var jobId = await jobStore.EnqueueAsync(JobKinds.Backup, null, DateTimeOffset.UtcNow, CancellationToken.None);
                    return await harness.Client.PostAsync($"/api/jobs/{jobId}/retry", content: null);
                },
            ],
            ["listBackups"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/backups");
                },
            ],
            ["startBackup"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/backups", content: null);
                },
            ],
            ["updateBackupRun"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTally.Data.TrueTallyDbContext>>();
                    await using var dbCtx = await dbFactory.CreateDbContextAsync();
                    var now = DateTimeOffset.UtcNow;
                    var run = new TrueTally.Data.Entities.BackupRunEntity
                    {
                        Reason = BackupReasons.Manual,
                        StartedAt = now,
                        FinishedAt = now,
                        Status = BackupStatuses.Done,
                        FileName = "contract-test.bak.enc",
                        SizeBytes = 128,
                        CopiedToMirror = false,
                        CopiedToExternal = false,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    dbCtx.BackupRuns.Add(run);
                    await dbCtx.SaveChangesAsync();
                    return await harness.Client.PatchAsJsonAsync($"/api/backups/{run.Id}", new { copiedToExternal = true });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync("/api/backups/999999", new { copiedToExternal = true });
                },
            ],
            ["uploadDocuments"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
                        maskedAccount: "XXXXXXX7701",
                        opening: 1000.00m,
                        rows:
                        [
                            ("01-11-26", "UPI/DR/123456789012/VENDOR/SBIN/vendor@oksbi/Tea", "-", 0m, 100.00m, 900.00m),
                        ],
                        closingDate: "30-11-26",
                        closing: 900.00m);

                    using var form = new MultipartFormDataContent();
                    form.Add(new ByteArrayContent(pdfBytes), "files", "contract-sbi.pdf");
                    var response = await harness.Client.PostAsync("/api/documents", form);
                    if (response.StatusCode == HttpStatusCode.Accepted)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        uploadedDocumentId = doc.RootElement[0].GetProperty("documentId").GetInt32();
                        var runner = harness.Services.GetRequiredService<JobRunner>();
                        while (await runner.ProcessNextPendingJobAsync())
                        {
                        }
                    }

                    return response;
                },
            ],
            ["listDocuments"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/documents");
                },
            ],
            ["getDocument"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/documents/{uploadedDocumentId!.Value}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/documents/999999");
                },
            ],
            ["getDocumentParseDiagnostics"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/documents/{uploadedDocumentId!.Value}/diagnostics");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/documents/999999/diagnostics");
                },
            ],
            ["retryDocument"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync($"/api/documents/{uploadedDocumentId!.Value}/retry", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    var badPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
                        maskedAccount: "XXXXXXX7701",
                        opening: 1000.00m,
                        rows:
                        [
                            ("01-11-26", "UPI/DR/123456789012/VENDOR/SBIN/vendor@oksbi/Tea", "-", 0m, 100.00m, 500.00m),
                        ],
                        closingDate: "30-11-26",
                        closing: 500.00m);

                    using var form = new MultipartFormDataContent();
                    form.Add(new ByteArrayContent(badPdf), "files", "contract-bad-sbi.pdf");
                    using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
                    using var uploadJson = JsonDocument.Parse(await uploadResp.Content.ReadAsStringAsync());
                    var rejectedDocId = uploadJson.RootElement[0].GetProperty("documentId").GetInt32();

                    var runner = harness.Services.GetRequiredService<JobRunner>();
                    while (await runner.ProcessNextPendingJobAsync())
                    {
                    }

                    return await harness.Client.PostAsync($"/api/documents/{rejectedDocId}/retry", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/documents/999999/retry", content: null);
                },
            ],
            ["getImportPreview"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/documents/{uploadedDocumentId!.Value}/preview");
                },
            ],
            ["commitImport"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        $"/api/documents/{uploadedDocumentId!.Value}/commit",
                        new { accountId = createdAccountId!.Value });
                },
            ],
            ["undoImport"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync($"/api/documents/{uploadedDocumentId!.Value}/undo", content: null);
                },
            ],
            ["listLines"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    // undoImport ran earlier in OpenAPI path order; re-commit so statement lines & entries exist.
                    using var recommit = await harness.Client.PostAsJsonAsync(
                        $"/api/documents/{uploadedDocumentId!.Value}/commit",
                        new { accountId = createdAccountId!.Value });
                    recommit.EnsureSuccessStatusCode();

                    var response = await harness.Client.GetAsync($"/api/lines?accountId={createdAccountId!.Value}&page=1&limit=20");
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        var first = doc.RootElement.GetProperty("items")[0];
                        committedLineKey = first.GetProperty("lineKey").GetString();
                        derivedEntryId = first.GetProperty("entryId").GetInt64();
                    }

                    return response;
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/lines?accountId={createdAccountId!.Value}&entryKind=unclassified&page=1");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/lines?accountId={createdAccountId!.Value}&categoryId=11&bucket=need");
                },
            ],
            ["setLabel"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PutAsJsonAsync(
                        $"/api/lines/{createdAccountId!.Value}/{committedLineKey!}/label",
                        new { entryKind = "spend", categoryId = 11, bucket = "need" });
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        derivedEntryId = doc.RootElement.GetProperty("entryId").GetInt64();
                    }

                    return response;
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync(
                        $"/api/lines/{createdAccountId!.Value}/{committedLineKey!}/label",
                        new
                        {
                            entryKind = "spend",
                            splits = new[]
                            {
                                new { categoryId = 11, amount = "1.00", bucket = "need" },
                            },
                        });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync(
                        $"/api/lines/{createdAccountId!.Value}/{new string('0', 64)}/label",
                        new { decideLater = true });
                },
            ],
            ["clearLabel"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.DeleteAsync(
                        $"/api/lines/{createdAccountId!.Value}/{committedLineKey!}/label");
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        derivedEntryId = doc.RootElement.GetProperty("entryId").GetInt64();
                    }

                    return response;
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync(
                        $"/api/lines/{createdAccountId!.Value}/{new string('0', 64)}/label");
                },
            ],
            ["bulkLabel"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/labels/bulk",
                        new
                        {
                            lines = new[]
                            {
                                new { accountId = createdAccountId!.Value, lineKey = committedLineKey! },
                            },
                            label = new { entryKind = "spend", categoryId = 11 },
                        });
                },
            ],
            ["listUnknownPayees"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/review/unknown-payees");
                },
            ],
            ["listEntries"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.GetAsync($"/api/entries?accountId={createdAccountId!.Value}");
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        derivedEntryId = doc.RootElement.GetProperty("items")[0].GetProperty("id").GetInt64();
                    }

                    return response;
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync(
                        $"/api/entries?accountId={createdAccountId!.Value}&origin=derived&sortBy=amount&sortDir=desc&page=1");
                },
            ],
            ["createManualEntry"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/entries",
                        new
                        {
                            entryDate = "2026-11-20",
                            kind = "adjustment",
                            description = "Contract manual adjustment",
                            postings = new object[]
                            {
                                new { accountId = createdAccountId!.Value, amount = "-25.00" },
                                new { categoryId = 11, amount = "25.00", bucket = "need" },
                            },
                        });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/entries",
                        new
                        {
                            entryDate = "2026-11-20",
                            kind = "adjustment",
                            description = "Contract unbalanced",
                            postings = new object[]
                            {
                                new { accountId = createdAccountId!.Value, amount = "-25.00" },
                                new { categoryId = 11, amount = "20.00" },
                            },
                        });
                },
            ],
            ["getEntry"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/entries/{derivedEntryId!.Value}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/entries/999999");
                },
            ],
            ["listCounterparties"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/counterparties");
                },
            ],
            ["createCounterparty"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/counterparties", new
                    {
                        displayName = "Contract Vendor",
                        kind = "merchant",
                        defaultCategoryId = 11,
                        defaultBucket = "need",
                        defaultEntryKind = "spend",
                    });
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdCounterpartyId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["updateCounterparty"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync($"/api/counterparties/{createdCounterpartyId!.Value}", new
                    {
                        displayName = "Contract Vendor Updated",
                        appliesFrom = (string?)null,
                    });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync("/api/counterparties/999999", new
                    {
                        displayName = "Missing",
                    });
                },
            ],
            ["listCounterpartyRules"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/counterparty-rules?counterpartyId={createdCounterpartyId!.Value}");
                },
            ],
            ["createCounterpartyRule"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
                    {
                        counterpartyId = createdCounterpartyId!.Value,
                        matchField = "vpa_prefix",
                        pattern = "vendor@",
                        appliesFrom = (string?)null,
                        priority = 100,
                    });
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdRuleId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["previewCounterpartyRule"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/counterparty-rules/preview", new
                    {
                        counterpartyId = createdCounterpartyId!.Value,
                        matchField = "vpa_prefix",
                        pattern = "vendor@",
                        appliesFrom = (string?)null,
                        priority = 100,
                    });
                },
            ],
            ["updateCounterpartyRule"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync($"/api/counterparty-rules/{createdRuleId!.Value}", new
                    {
                        counterpartyId = createdCounterpartyId!.Value,
                        matchField = "vpa_prefix",
                        pattern = "vendor@",
                        appliesFrom = "2026-11-01",
                        priority = 90,
                    });
                },
            ],
            ["retireCounterpartyRule"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync($"/api/counterparty-rules/{createdRuleId!.Value}");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync("/api/counterparty-rules/999999");
                },
            ],
            ["listTransfers"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/transfers");
                },
            ],
            ["createTransferLink"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    using var secondAccResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
                    {
                        kind = "savings",
                        name = "Contract Axis Transfer",
                        institution = "sbi",
                        maskedIdentifier = "7799",
                        openingDate = "2026-12-01",
                        openingBalance = "500.00",
                    });
                    secondAccResp.EnsureSuccessStatusCode();
                    using (var accDoc = JsonDocument.Parse(await secondAccResp.Content.ReadAsStringAsync()))
                    {
                        secondAccountId = accDoc.RootElement.GetProperty("id").GetInt32();
                    }

                    var secondPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
                        maskedAccount: "XXXXXXX7799",
                        opening: 500.00m,
                        rows:
                        [
                            ("02-12-26", "NEFT TRANSFER IN", "-", 100.00m, 0m, 600.00m),
                        ],
                        closingDate: "10-12-26",
                        closing: 600.00m);
                    using var form = new MultipartFormDataContent();
                    form.Add(new ByteArrayContent(secondPdf), "files", "contract-second.pdf");
                    using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
                    uploadResp.EnsureSuccessStatusCode();
                    int secondDocId;
                    using (var upDoc = JsonDocument.Parse(await uploadResp.Content.ReadAsStringAsync()))
                    {
                        secondDocId = upDoc.RootElement[0].GetProperty("documentId").GetInt32();
                    }

                    var runner = harness.Services.GetRequiredService<JobRunner>();
                    while (await runner.ProcessNextPendingJobAsync())
                    {
                    }

                    using var commitResp = await harness.Client.PostAsJsonAsync(
                        $"/api/documents/{secondDocId}/commit",
                        new { accountId = secondAccountId.Value });
                    commitResp.EnsureSuccessStatusCode();

                    using var secondLinesResp = await harness.Client.GetAsync($"/api/lines?accountId={secondAccountId.Value}");
                    secondLinesResp.EnsureSuccessStatusCode();
                    using (var linesDoc = JsonDocument.Parse(await secondLinesResp.Content.ReadAsStringAsync()))
                    {
                        secondLineKey = linesDoc.RootElement.GetProperty("items")[0].GetProperty("lineKey").GetString();
                    }

                    using (var labelSecondResp = await harness.Client.PutAsJsonAsync(
                        $"/api/lines/{secondAccountId.Value}/{secondLineKey!}/label",
                        new { entryKind = "transfer" }))
                    {
                        labelSecondResp.EnsureSuccessStatusCode();
                    }

                    var createResp = await harness.Client.PostAsJsonAsync("/api/transfers", new
                    {
                        kind = "own_account",
                        from = new { accountId = createdAccountId!.Value, lineKey = committedLineKey! },
                        to = new { accountId = secondAccountId.Value, lineKey = secondLineKey! },
                    });
                    if (createResp.StatusCode == HttpStatusCode.Created)
                    {
                        using var trDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
                        createdTransferId = trDoc.RootElement.GetProperty("id").GetInt32();
                    }

                    return createResp;
                },
            ],
            ["confirmTransfer"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync($"/api/transfers/{createdTransferId!.Value}/confirm", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/transfers/999999/confirm", content: null);
                },
            ],
            ["rejectTransfer"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    suggestedTransferId = createdTransferId;
                    return await harness.Client.PostAsync($"/api/transfers/{suggestedTransferId!.Value}/reject", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/transfers/999999/reject", content: null);
                },
            ],
            ["getCoverage"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/coverage");
                },
            ],
            ["listMonths"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/months");
                },
            ],
            ["getCloseChecklist"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/months/2026-11/checklist");
                },
            ],
            ["closeMonth"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/months/2026-11/close", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/months/2026-12/close", content: null);
                },
            ],
            ["addCoverageExemption"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/months/2026-12/exemptions",
                        new { accountId = secondAccountId!.Value, reason = "No statement yet" });
                },
            ],
            ["listImportSessions"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/import-sessions");
                },
            ],
            ["startImportSession"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/import-sessions", new { targetMonth = "2026-12" });
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        startedSessionId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/import-sessions", new { targetMonth = "2026-12" });
                },
            ],
            ["endImportSession"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync($"/api/import-sessions/{startedSessionId!.Value}/end", content: null);
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsync("/api/import-sessions/999999/end", content: null);
                },
            ],
            ["getMonthlySpending"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/analytics/spending?month=2026-11");
                },
            ],
            ["getAggregateSpending"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/analytics/spending/aggregate?months=2026-10,2026-11");
                },
            ],
            ["getSpendingTrend"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/analytics/spending/trend?from=2026-10&to=2026-11");
                },
            ],
            ["lock"] =
            [
                () => harness.Client.PostAsync("/api/session/lock", content: null),
            ],
            ["getLlmUsage"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/llm/usage?month=2026-12");
                },
            ],
            ["askKbChat"] =
            [
                () => harness.CreateAnonymousClient().PostAsJsonAsync(
                    "/api/kb/chat",
                    new { messages = new[] { new { role = "user", content = "Hello" } } }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/kb/chat",
                        new { messages = Array.Empty<object>() });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/kb/chat",
                        new { messages = new[] { new { role = "user", content = "How do I split an RD maturity?" } } });
                },
            ],
            ["listExtractionReviews"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
                    int cardDocId;
                    await using (var db = await dbFactory.CreateDbContextAsync())
                    {
                        var now = DateTimeOffset.UtcNow;
                        var doc = new SourceDocumentEntity
                        {
                            Sha256 = System.Security.Cryptography.SHA256.HashData("contract-card-doc"u8),
                            DocType = DocTypes.AxisCard,
                            OriginalFilename = "axis-card-contract.pdf",
                            SizeBytes = 128,
                            Status = DocumentStatuses.Parsing,
                            ReceivedAt = now,
                            CreatedAt = now,
                            UpdatedAt = now,
                        };
                        db.SourceDocuments.Add(doc);
                        await db.SaveChangesAsync();
                        cardDocId = doc.Id;
                    }

                    var reviewService = harness.Services.GetRequiredService<ExtractionReviewService>();
                    var created = await reviewService.CreateOpenReviewAsync(
                        cardDocId,
                        llmCallId: null,
                        extractedJson: """{"openingBalance":"0.00","closingBalance":"99.00","lines":[{"postingDate":"2026-11-05","amount":"100.00","direction":"D","description":"SHOP"}]}""",
                        failedCheck: "closing_balance",
                        failedDetail: "closing_balance at document: expected 100.00, found 99.00",
                        CancellationToken.None);
                    extractionReviewId = created.Id;

                    return await harness.Client.GetAsync("/api/extraction-reviews?state=open");
                },
            ],
            ["getExtractionReview"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync($"/api/extraction-reviews/{extractionReviewId}");
                },
            ],
            ["updateExtractionReview"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync(
                        $"/api/extraction-reviews/{extractionReviewId}",
                        new { extractedJson = "not-json" });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync(
                        $"/api/extraction-reviews/{extractionReviewId}",
                        new
                        {
                            extractedJson = """{"openingBalance":"0.00","closingBalance":"100.00","lines":[{"postingDate":"2026-11-05","amount":"100.00","direction":"D","description":"SHOP"}]}""",
                        });
                },
            ],
            ["discardExtractionReview"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
                    int discardDocId;
                    await using (var db = await dbFactory.CreateDbContextAsync())
                    {
                        var now = DateTimeOffset.UtcNow;
                        var doc = new SourceDocumentEntity
                        {
                            Sha256 = System.Security.Cryptography.SHA256.HashData("contract-card-discard"u8),
                            DocType = DocTypes.AxisCard,
                            OriginalFilename = "axis-card-discard.pdf",
                            SizeBytes = 128,
                            Status = DocumentStatuses.Parsing,
                            ReceivedAt = now,
                            CreatedAt = now,
                            UpdatedAt = now,
                        };
                        db.SourceDocuments.Add(doc);
                        await db.SaveChangesAsync();
                        discardDocId = doc.Id;
                    }

                    var reviewService = harness.Services.GetRequiredService<ExtractionReviewService>();
                    var created = await reviewService.CreateOpenReviewAsync(
                        discardDocId,
                        llmCallId: null,
                        extractedJson: """{"openingBalance":"0.00","closingBalance":"99.00","lines":[]}""",
                        failedCheck: "closing_balance",
                        failedDetail: "closing_balance at document: expected 0.00, found 99.00",
                        CancellationToken.None);

                    return await harness.Client.PostAsync($"/api/extraction-reviews/{created.Id}/discard", content: null);
                },
            ],
            ["listFixedDeposits"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/fixed-deposits");
                },
            ],
            ["createFixedDeposit"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/fixed-deposits", new
                    {
                        accountId = createdAccountId,
                        kind = "fd",
                        principalOrInstalment = "100000.00",
                        annualRatePercent = "7.25",
                        compounding = "quarterly",
                        startDate = "2026-01-01",
                        maturityDate = "2027-01-01",
                        maturityAmount = "107449.00",
                    });
                    if (response.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdFixedDepositId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["updateFixedDeposit"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync(
                        $"/api/fixed-deposits/{createdFixedDepositId}",
                        new { annualRatePercent = "7.50" });
                },
            ],
            ["deleteFixedDeposit"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync($"/api/fixed-deposits/{createdFixedDepositId}");
                },
            ],
            ["listInsurancePolicies"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/insurance-policies");
                },
            ],
            ["createInsurancePolicy"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    var response = await harness.Client.PostAsJsonAsync("/api/insurance-policies", new
                    {
                        name = "Contract Term Shield",
                        insurer = "HDFC Life",
                        kind = "term",
                        sumAssured = "10000000.00",
                        premium = "22000.00",
                        frequency = "yearly",
                        renewalDate = "2027-06-01",
                    });
                    if (response.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdPolicyId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["updateInsurancePolicy"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync(
                        $"/api/insurance-policies/{createdPolicyId}",
                        new { premium = "23000.00" });
                },
            ],
            ["deleteInsurancePolicy"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync($"/api/insurance-policies/{createdPolicyId}");
                },
            ],
            ["listLoans"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/loans");
                },
            ],
            ["createLoan"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    using (var loanAcctResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
                    {
                        kind = AccountKinds.Loan,
                        name = "Contract Car Loan",
                        institution = Institutions.Sbi,
                        maskedIdentifier = "7001",
                        openingDate = "2026-01-01",
                        openingBalance = "-400000.00",
                    }))
                    {
                        loanAcctResp.EnsureSuccessStatusCode();
                        using var acctDoc = JsonDocument.Parse(await loanAcctResp.Content.ReadAsStringAsync());
                        loanAccountId = acctDoc.RootElement.GetProperty("id").GetInt32();
                    }

                    var response = await harness.Client.PostAsJsonAsync("/api/loans", new
                    {
                        accountId = loanAccountId,
                        principal = "400000.00",
                        annualRatePercent = "8.75",
                        startDate = "2026-01-01",
                        emi = "12500.00",
                        tenureMonths = 36,
                        purpose = "Vehicle",
                    });
                    if (response.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                        createdLoanId = doc.RootElement.GetProperty("id").GetInt32();
                    }

                    return response;
                },
            ],
            ["updateLoan"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync(
                        $"/api/loans/{createdLoanId}",
                        new { emi = "13000.00" });
                },
            ],
            ["deleteLoan"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync($"/api/loans/{createdLoanId}");
                },
            ],
            ["listValuations"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/valuations");
                },
            ],
            ["createManualValuation"] =
            [
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/valuations", new
                    {
                        accountId = createdAccountId,
                        asOf = "2026-12-01",
                        valueInr = "150000.00",
                        costInr = "120000.00",
                        instrumentName = "Contract Equity Fund",
                        instrumentKind = "mf",
                    });
                },
            ],
            ["resetImports"] =
            [
                () => harness.CreateAnonymousClient().PostAsJsonAsync(
                    "/api/imports/reset",
                    new { passphrase = "dev", confirmWipe = true }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/imports/reset",
                        new { passphrase = "dev", confirmWipe = false });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync(
                        "/api/imports/reset",
                        new { passphrase = "wrong-passphrase-contract", confirmWipe = true });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    var runner = harness.Services.GetRequiredService<JobRunner>();
                    while (await runner.ProcessNextPendingJobAsync())
                    {
                    }

                    return await harness.Client.PostAsJsonAsync(
                        "/api/imports/reset",
                        new { passphrase = "dev", confirmWipe = true });
                },
            ],
            ["listInvestments"] =
            [
                () => harness.CreateAnonymousClient().GetAsync("/api/investments"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/investments");
                },
            ],
            ["getInvestmentDetail"] =
            [
                () => harness.CreateAnonymousClient().GetAsync("/api/investments/999999"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/investments/999999");
                },
            ],
            ["listSips"] =
            [
                () => harness.CreateAnonymousClient().GetAsync("/api/sips"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/sips");
                },
            ],
            ["createSip"] =
            [
                () => harness.CreateAnonymousClient().PostAsJsonAsync("/api/sips", new { }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/sips", new
                    {
                        instrumentId = 999999,
                        labelPattern = "ICCL",
                        amount = "5000.00",
                        frequency = "monthly",
                    });
                },
            ],
            ["updateSip"] =
            [
                () => harness.CreateAnonymousClient().PatchAsJsonAsync("/api/sips/999999", new { active = false }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync("/api/sips/999999", new { active = false });
                },
            ],
            ["deleteSip"] =
            [
                () => harness.CreateAnonymousClient().DeleteAsync("/api/sips/999999"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync("/api/sips/999999");
                },
            ],
            ["getInvestmentsOverview"] =
            [
                () => harness.CreateAnonymousClient().GetAsync("/api/investments/overview"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/investments/overview");
                },
            ],
            ["setStockWalletAccount"] =
            [
                () => harness.CreateAnonymousClient().PutAsJsonAsync("/api/investments/wallet", new { accountId = (int?)null }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync("/api/investments/wallet", new { accountId = 999999 });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PutAsJsonAsync("/api/investments/wallet", new { accountId = (int?)null });
                },
            ],
            ["createCostAllocation"] =
            [
                () => harness.CreateAnonymousClient().PostAsJsonAsync("/api/investments/cost-allocations", new { }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/investments/cost-allocations", new { });
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/investments/cost-allocations", new
                    {
                        instrumentId = 999999,
                        allocationDate = "2026-12-01",
                        amountInr = "1000.00",
                        kind = "buy",
                    });
                },
            ],
            ["bulkAllocateStockCost"] =
            [
                () => harness.CreateAnonymousClient().PostAsJsonAsync("/api/investments/cost-allocations/bulk", new { }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PostAsJsonAsync("/api/investments/cost-allocations/bulk", new
                    {
                        allocationDate = "2026-12-01",
                        items = Array.Empty<object>(),
                    });
                },
            ],
            ["deleteCostAllocation"] =
            [
                () => harness.CreateAnonymousClient().DeleteAsync("/api/investments/cost-allocations/999999"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.DeleteAsync("/api/investments/cost-allocations/999999");
                },
            ],
            ["updateInstrumentTags"] =
            [
                () => harness.CreateAnonymousClient().PatchAsJsonAsync("/api/investments/999999/tags", new { sector = "IT" }),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.PatchAsJsonAsync("/api/investments/999999/tags", new { sector = "IT" });
                },
            ],
            ["getNetWorth"] =
            [
                () => harness.CreateAnonymousClient().GetAsync("/api/net-worth"),
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/net-worth?asOf=invalid");
                },
                async () =>
                {
                    await harness.UnlockAsync();
                    return await harness.Client.GetAsync("/api/net-worth");
                },
            ],
        };
    }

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
