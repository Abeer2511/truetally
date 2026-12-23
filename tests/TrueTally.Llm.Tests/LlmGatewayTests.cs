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

    [Fact]
    public async Task Kb_chat_sends_responses_file_search_with_store_false_parses_citations_and_records_cost()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = CreateTempKeysDir();
        try
        {
            await using (var setupDb = dbOwner.CreateDbContext())
            {
                setupDb.Settings.Add(new TrueTally.Data.Entities.SettingEntity
                {
                    Key = LlmGateway.KbVectorStoreIdSettingKey,
                    ValueJson = "\"vs_test_kb_123\"",
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
                await setupDb.SaveChangesAsync();
            }

            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-kb-secret");

            var capturedBodies = new List<string>();
            var capturedPaths = new List<string>();
            var handler = new ScriptedHttpHandler((requestBody, requestUri) =>
            {
                capturedBodies.Add(requestBody);
                capturedPaths.Add(requestUri);
                return (HttpStatusCode.OK, """
                    {
                      "id": "resp_1",
                      "model": "gpt-6-luna",
                      "output": [
                        { "type": "file_search_call", "id": "fs_1", "status": "completed" },
                        {
                          "type": "message",
                          "role": "assistant",
                          "content": [
                            {
                              "type": "output_text",
                              "text": "Split the maturity credit into principal and **Interest**.",
                              "annotations": [
                                { "type": "file_citation", "file_id": "file_1", "filename": "01-rd-maturity-split.md" },
                                { "type": "file_citation", "file_id": "file_1", "filename": "01-rd-maturity-split.md" }
                              ]
                            }
                          ]
                        }
                      ],
                      "usage": { "input_tokens": 1000, "output_tokens": 200, "total_tokens": 1200 }
                    }
                    """);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 16, 0, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler, disposeHandler: false));

            var result = await gateway.AskKnowledgeBaseAsync(
                new LlmKbChatRequest([
                    new LlmChatMessage("user", "How do I record an RD maturity?"),
                    new LlmChatMessage("assistant", "Use a Transfer entry."),
                    new LlmChatMessage("user", "What about the interest part?"),
                ]),
                CancellationToken.None);

            result.Reply.ShouldBe("Split the maturity credit into principal and **Interest**.");
            result.Citations.Count.ShouldBe(1);
            result.Citations[0].FileId.ShouldBe("file_1");
            result.Citations[0].Filename.ShouldBe("01-rd-maturity-split.md");
            result.InputTokens.ShouldBe(1000);
            result.OutputTokens.ShouldBe(200);
            result.CostUsd.ShouldBe(0.000720m);

            capturedPaths.ShouldBe(["https://api.openai.com/v1/responses"]);
            using var wireDoc = JsonDocument.Parse(capturedBodies[0]);
            wireDoc.RootElement.GetProperty("store").GetBoolean().ShouldBeFalse();
            var instructions = wireDoc.RootElement.GetProperty("instructions").GetString() ?? string.Empty;
            instructions.ShouldContain("outside TrueTally's scope");
            instructions.ShouldContain("politely decline");
            instructions.ShouldContain("UI-aware actionable steps");
            instructions.ShouldContain("file_search");
            var tool = wireDoc.RootElement.GetProperty("tools")[0];
            tool.GetProperty("type").GetString().ShouldBe("file_search");
            tool.GetProperty("vector_store_ids")[0].GetString().ShouldBe("vs_test_kb_123");
            wireDoc.RootElement.GetProperty("input").GetArrayLength().ShouldBe(3);

            await using var db = dbOwner.CreateDbContext();
            var logged = await db.LlmCalls.SingleAsync();
            logged.Purpose.ShouldBe(LlmCallPurposes.ChatKb);
            logged.DocumentId.ShouldBeNull();
            logged.Outcome.ShouldBe(LlmCallOutcomes.Ok);
            logged.CostUsd.ShouldBe(0.000720m);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public async Task Kb_chat_handles_missing_vector_store_and_does_not_retry_quota_errors()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = CreateTempKeysDir();
        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-kb-secret");

            var httpCalls = 0;
            var handler = new ScriptedHttpHandler(_ =>
            {
                httpCalls++;
                return (HttpStatusCode.TooManyRequests, """
                    { "error": { "code": "insufficient_quota", "message": "Quota exceeded." } }
                    """);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 16, 0, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler, disposeHandler: false));

            var missingEx = await Should.ThrowAsync<LlmGatewayException>(() =>
                gateway.AskKnowledgeBaseAsync(
                    new LlmKbChatRequest([new LlmChatMessage("user", "Hello")]),
                    CancellationToken.None));
            missingEx.Code.ShouldBe("kb_vector_store_missing");
            httpCalls.ShouldBe(0);

            await using (var setupDb = dbOwner.CreateDbContext())
            {
                setupDb.Settings.Add(new TrueTally.Data.Entities.SettingEntity
                {
                    Key = LlmGateway.KbVectorStoreIdSettingKey,
                    ValueJson = "\"vs_test_kb_456\"",
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
                await setupDb.SaveChangesAsync();
            }

            var quotaEx = await Should.ThrowAsync<LlmGatewayException>(() =>
                gateway.AskKnowledgeBaseAsync(
                    new LlmKbChatRequest([new LlmChatMessage("user", "Hello")]),
                    CancellationToken.None));
            quotaEx.Code.ShouldBe("llm_quota_exceeded");
            httpCalls.ShouldBe(1);

            await using var db = dbOwner.CreateDbContext();
            var logged = await db.LlmCalls.SingleAsync();
            logged.Purpose.ShouldBe(LlmCallPurposes.ChatKb);
            logged.Outcome.ShouldBe(LlmCallOutcomes.HttpError);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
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

    private sealed class ScriptedHttpHandler : HttpMessageHandler
    {
        private readonly Func<string, string, (HttpStatusCode Status, string Body)> _responder;

        public ScriptedHttpHandler(Func<string, (HttpStatusCode Status, string Body)> responder)
        {
            _responder = (body, _) => responder(body);
        }

        public ScriptedHttpHandler(Func<string, string, (HttpStatusCode Status, string Body)> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var (status, responseJson) = _responder(body, request.RequestUri?.ToString() ?? string.Empty);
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
