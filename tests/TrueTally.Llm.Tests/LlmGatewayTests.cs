using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Importers;
using TrueTally.Llm;
using TrueTally.Security;

namespace TrueTally.Llm.Tests;

public sealed class LlmGatewayTests
{
    private static readonly JsonElement SampleSchema = JsonDocument.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["total"],
          "properties": {
            "total": { "type": "string" }
          }
        }
        """).RootElement.Clone();

    [Fact]
    public async Task Gateway_sends_store_false_json_schema_and_records_cost_without_exposing_secrets()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = CreateTempKeysDir();
        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-secret-key-not-logged");

            var capturedBodies = new List<string>();
            var handler = new ScriptedHttpHandler(requestBody =>
            {
                capturedBodies.Add(requestBody);
                return (HttpStatusCode.OK, """
                    {
                      "id": "chatcmpl-1",
                      "object": "chat.completion",
                      "created": 1733900000,
                      "model": "gpt-6-luna",
                      "choices": [
                        {
                          "index": 0,
                          "message": { "role": "assistant", "content": "{\"total\":\"4200.50\"}" },
                          "finish_reason": "stop"
                        }
                      ],
                      "usage": { "prompt_tokens": 1000, "completion_tokens": 200, "total_tokens": 1200 }
                    }
                    """);
            });

            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                clock,
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler, disposeHandler: false));

            var result = await gateway.ExtractCardStatementAsync(
                BuildRequest("Credit card statement summary text"),
                CancellationToken.None);

            result.JsonPayload.ShouldBe("""{"total":"4200.50"}""");
            result.ModelReturned.ShouldBe("gpt-6-luna");
            result.InputTokens.ShouldBe(1000);
            result.OutputTokens.ShouldBe(200);
            result.Attempts.ShouldBe((byte)1);
            result.CostUsd.ShouldBe(0.000720m);

            capturedBodies.Count.ShouldBe(1);
            using var wireDoc = JsonDocument.Parse(capturedBodies[0]);
            wireDoc.RootElement.GetProperty("store").GetBoolean().ShouldBeFalse();
            wireDoc.RootElement.GetProperty("response_format").GetProperty("type").GetString().ShouldBe("json_schema");

            await using var db = dbOwner.CreateDbContext();
            var logged = await db.LlmCalls.SingleAsync();
            logged.Outcome.ShouldBe(LlmCallOutcomes.Ok);
            logged.Attempt.ShouldBe((byte)1);
            logged.CostUsd.ShouldBe(0.000720m);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public async Task Token_precheck_refuses_oversized_document_before_sending_http_request()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = CreateTempKeysDir();
        try
        {
            await using (var setupDb = dbOwner.CreateDbContext())
            {
                var setting = await setupDb.Settings.SingleAsync(s => s.Key == LlmGateway.MaxInputTokensSettingKey);
                setting.ValueJson = "50";
                await setupDb.SaveChangesAsync();
            }

            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-key");

            var httpCalls = 0;
            var handler = new ScriptedHttpHandler(_ =>
            {
                httpCalls++;
                return (HttpStatusCode.OK, "{}");
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler, disposeHandler: false));

            var ex = await Should.ThrowAsync<LlmGatewayException>(() =>
                gateway.ExtractCardStatementAsync(BuildRequest(new string('X', 500)), CancellationToken.None));

            ex.Code.ShouldBe("refused_size");
            httpCalls.ShouldBe(0);

            await using var db = dbOwner.CreateDbContext();
            var logged = await db.LlmCalls.SingleAsync();
            logged.Outcome.ShouldBe(LlmCallOutcomes.RefusedSize);
            logged.CostUsd.ShouldBe(0m);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public async Task Invalid_json_retries_once_on_same_model_and_succeeds_without_retried_429_quota_calls()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = CreateTempKeysDir();
        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-key");

            var callIndex = 0;
            var handler = new ScriptedHttpHandler(_ =>
            {
                callIndex++;
                if (callIndex == 1)
                {
                    return (HttpStatusCode.OK, """
                        {
                          "id": "chatcmpl-bad",
                          "object": "chat.completion",
                          "created": 1733900000,
                          "model": "gpt-6-luna",
                          "choices": [
                            { "index": 0, "message": { "role": "assistant", "content": "NOT_JSON" }, "finish_reason": "stop" }
                          ],
                          "usage": { "prompt_tokens": 500, "completion_tokens": 20, "total_tokens": 520 }
                        }
                        """);
                }

                if (callIndex == 2)
                {
                    return (HttpStatusCode.OK, """
                        {
                          "id": "chatcmpl-good",
                          "object": "chat.completion",
                          "created": 1733900001,
                          "model": "gpt-6-luna",
                          "choices": [
                            { "index": 0, "message": { "role": "assistant", "content": "{\"total\":\"99.00\"}" }, "finish_reason": "stop" }
                          ],
                          "usage": { "prompt_tokens": 500, "completion_tokens": 30, "total_tokens": 530 }
                        }
                        """);
                }

                return (HttpStatusCode.TooManyRequests, """
                    {
                      "error": {
                        "message": "You exceeded your current quota.",
                        "type": "insufficient_quota",
                        "param": null,
                        "code": "insufficient_quota"
                      }
                    }
                    """);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler, disposeHandler: false));

            var ok = await gateway.ExtractPayslipAsync(
                BuildRequest("Payslip text", purpose: LlmCallPurposes.ExtractPayslip),
                CancellationToken.None);
            ok.Attempts.ShouldBe((byte)2);
            ok.JsonPayload.ShouldBe("""{"total":"99.00"}""");

            // 3rd call hits HTTP 429 insufficient_quota -> must NOT automatically retry (callIndex remains 3).
            var quotaEx = await Should.ThrowAsync<LlmGatewayException>(() =>
                gateway.ExtractForm16Async(
                    BuildRequest("Form 16 text", purpose: LlmCallPurposes.ExtractForm16),
                    CancellationToken.None));
            quotaEx.Code.ShouldBe("llm_quota_exceeded");
            callIndex.ShouldBe(3);

            await using var db = dbOwner.CreateDbContext();
            var calls = await db.LlmCalls.OrderBy(static c => c.Id).ToListAsync();
            calls.Count.ShouldBe(3);
            calls[0].Outcome.ShouldBe(LlmCallOutcomes.InvalidJson);
            calls[1].Outcome.ShouldBe(LlmCallOutcomes.Ok);
            calls[2].Outcome.ShouldBe(LlmCallOutcomes.HttpError);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public void Visual_text_extractor_formats_word_pages_in_reading_order()
    {
        var doc = new WordDocument(
            WordDocument.CurrentFormatVersion,
            [
                new WordPage(1, 595, 842,
                [
                    new WordBox("World", 80, 700, 30, 10, 10),
                    new WordBox("Hello", 20, 701, 25, 10, 10),
                    new WordBox("Row2", 20, 680, 25, 10, 10),
                ]),
            ]);

        var pages = PdfVisualTextExtractor.ExtractPages(doc);
        pages.Count.ShouldBe(1);
        pages[0].Lines.ShouldBe(["Hello World", "Row2"]);
        PdfVisualTextExtractor.FormatDocumentPromptText(pages).ShouldContain("=== PAGE 1 ===");

        var columnSeparated = PdfVisualTextExtractor.ExtractPages(doc, columnSeparator: " | ");
        columnSeparated[0].Lines.ShouldBe(["Hello | World", "Row2"]);
    }

    private static LlmStructuredRequest BuildRequest(
        string text,
        string purpose = LlmCallPurposes.ExtractCard) =>
        new(
            Purpose: purpose,
            DocumentId: null,
            SystemPrompt: "Extract structured statement JSON.",
            DocumentText: text,
            SchemaName: "statement_test",
            SchemaDescription: "Statement JSON test schema",
            JsonSchema: SampleSchema,
            PromptVersion: "v1",
            SchemaVersion: "1");

    private static string CreateTempKeysDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "truetally-llm-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed class ScriptedHttpHandler(Func<string, (HttpStatusCode Status, string Body)> responder)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var (status, responseJson) = responder(body);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class TemporaryLocalDb : IDbContextFactory<TrueTallyDbContext>, IAsyncDisposable
    {
        private readonly string _connectionString;
        private readonly DbContextOptions<TrueTallyDbContext> _options;

        public TemporaryLocalDb()
        {
            var dbName = $"tt_test_{Guid.NewGuid():N}";
            _connectionString = LocalDbGuard.BuildLocalDbConnectionString(dbName);
            LocalDbGuard.EnsureLocalDb(_connectionString);
            _options = new DbContextOptionsBuilder<TrueTallyDbContext>()
                .UseSqlServer(_connectionString)
                .Options;
        }

        public TrueTallyDbContext CreateDbContext() => new(_options);

        public async Task InitializeAsync()
        {
            await using var db = CreateDbContext();
            await db.Database.MigrateAsync();
        }

        public async ValueTask DisposeAsync()
        {
            LocalDbGuard.EnsureLocalDb(_connectionString);
            await using var db = CreateDbContext();
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
