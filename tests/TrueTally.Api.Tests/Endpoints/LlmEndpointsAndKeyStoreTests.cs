using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Security;

namespace TrueTally.Api.Tests.Endpoints;

public sealed class LlmEndpointsAndKeyStoreTests
{
    [Fact]
    public async Task Usage_endpoint_and_settings_update_track_monthly_costs_soft_warning_and_dpapi_key_state()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var initialUsage = await harness.Client.GetFromJsonAsync<LlmUsageDto>("/api/llm/usage?month=2026-12");
        initialUsage.ShouldNotBeNull();
        initialUsage.Month.ShouldBe("2026-12");
        initialUsage.Model.ShouldBe("gpt-6-luna");
        initialUsage.OpenAiKeyConfigured.ShouldBeFalse();
        initialUsage.CallCount.ShouldBe(0);
        initialUsage.TotalCostUsd.ShouldBe("0.000000");
        initialUsage.LastCallOutcome.ShouldBeNull();
        initialUsage.LastCallAt.ShouldBeNull();

        var initialHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        initialHealth!.Components.Single(c => c.Name == "openai_key").Status.ShouldBe("warn");

        // Configure key through OpenAiKeyStore (DPAPI-compatible test protector in harness) and patch LLM settings.
        var keyStore = harness.Services.GetRequiredService<OpenAiKeyStore>();
        const string fakeApiKey = "sk-proj-fake-key-for-unit-test";
        keyStore.SaveApiKey(fakeApiKey);
        keyStore.TryReadApiKey().ShouldBe(fakeApiKey);

        var keySetHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        keySetHealth!.Components.Single(c => c.Name == "openai_key").Status.ShouldBe("ok");

        using (var patchResp = await harness.Client.PatchAsJsonAsync("/api/settings", new
        {
            llmModel = "gpt-5-mini",
            llmSoftWarningUsd = "1.50",
            llmMaxInputTokensPerDoc = 32000,
        }))
        {
            patchResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var settings = await patchResp.Content.ReadFromJsonAsync<SettingsDto>();
            settings!.LlmModel.ShouldBe("gpt-5-mini");
            settings.LlmSoftWarningUsd.ShouldBe("1.50");
            settings.LlmMaxInputTokensPerDoc.ShouldBe(32000);
        }

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.LlmCalls.Add(new LlmCallEntity
            {
                Purpose = LlmCallPurposes.ExtractCard,
                ModelRequested = "gpt-5-mini",
                ModelReturned = "gpt-5-mini",
                PromptVersion = "v1",
                SchemaVersion = "1",
                InputTokens = 2000,
                OutputTokens = 500,
                CostUsd = 1.600000m,
                LatencyMs = 310,
                Outcome = LlmCallOutcomes.Ok,
                Attempt = 1,
                At = new DateTimeOffset(2026, 12, 11, 9, 30, 0, TimeSpan.Zero),
            });
            await db.SaveChangesAsync();
        }

        var updatedUsage = await harness.Client.GetFromJsonAsync<LlmUsageDto>("/api/llm/usage");
        updatedUsage.ShouldNotBeNull();
        updatedUsage.OpenAiKeyConfigured.ShouldBeTrue();
        updatedUsage.Model.ShouldBe("gpt-5-mini");
        updatedUsage.CallCount.ShouldBe(1);
        updatedUsage.InputTokens.ShouldBe(2000);
        updatedUsage.OutputTokens.ShouldBe(500);
        updatedUsage.TotalCostUsd.ShouldBe("1.600000");
        updatedUsage.SoftWarningUsd.ShouldBe("1.50");
        updatedUsage.SoftWarningTriggered.ShouldBeTrue();
        updatedUsage.LastCallOutcome.ShouldBe(LlmCallOutcomes.Ok);
        updatedUsage.LastCallAt.ShouldNotBeNull();
        updatedUsage.RecentCalls.Count.ShouldBe(1);

        // If the most recent AI call failed, openai_key health switches to warn and /api/llm/usage surfaces it.
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.LlmCalls.Add(new LlmCallEntity
            {
                Purpose = LlmCallPurposes.ExtractCard,
                ModelRequested = "gpt-5-mini",
                ModelReturned = null,
                PromptVersion = "card-v3",
                SchemaVersion = "1",
                InputTokens = 100,
                OutputTokens = 0,
                CostUsd = 0m,
                LatencyMs = 200,
                Outcome = LlmCallOutcomes.HttpError,
                Attempt = 1,
                At = new DateTimeOffset(2026, 12, 11, 9, 45, 0, TimeSpan.Zero),
            });
            await db.SaveChangesAsync();
        }

        var failedHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        var openAiHealth = failedHealth!.Components.Single(c => c.Name == "openai_key");
        openAiHealth.Status.ShouldBe("warn");
        openAiHealth.Message.ShouldContain("last AI call failed");

        var afterFailUsage = await harness.Client.GetFromJsonAsync<LlmUsageDto>("/api/llm/usage");
        afterFailUsage!.LastCallOutcome.ShouldBe(LlmCallOutcomes.HttpError);

        // Verify bad month parameter returns 400 validation_failed.
        using (var badMonth = await harness.Client.GetAsync("/api/llm/usage?month=2026-13"))
        {
            badMonth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var errDoc = JsonDocument.Parse(await badMonth.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("validation_failed");
        }

        // Verify KB chat validation and unconfigured Vector Store response.
        using (var emptyMsgs = await harness.Client.PostAsJsonAsync("/api/kb/chat", new { messages = Array.Empty<object>() }))
        {
            emptyMsgs.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var assistantLast = await harness.Client.PostAsJsonAsync("/api/kb/chat", new
        {
            messages = new[] { new { role = "assistant", content = "Hi" } },
        }))
        {
            assistantLast.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var missingVs = await harness.Client.PostAsJsonAsync("/api/kb/chat", new
        {
            messages = new[] { new { role = "user", content = "How do I split an RD maturity?" } },
        }))
        {
            missingVs.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using var errDoc = JsonDocument.Parse(await missingVs.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("kb_vector_store_missing");
        }

        // Verify Vector Store ID setting validation.
        using (var badVs = await harness.Client.PatchAsJsonAsync("/api/settings", new { llmKbVectorStoreId = "not-a-vs-id" }))
        {
            badVs.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var okVs = await harness.Client.PatchAsJsonAsync("/api/settings", new { llmKbVectorStoreId = "vs_test_123" }))
        {
            okVs.StatusCode.ShouldBe(HttpStatusCode.OK);
            var settings = await okVs.Content.ReadFromJsonAsync<SettingsDto>();
            settings!.LlmKbVectorStoreId.ShouldBe("vs_test_123");
        }

        LogScan.AssertClean(harness.LogSink, [fakeApiKey, "How do I split an RD maturity?"]);
    }
}
