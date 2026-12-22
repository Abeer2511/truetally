using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Shouldly;
using TrueTally.Api.Documents;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Documents;

public sealed class CdslCasImportTests
{
    private sealed class FakeCasparserRunner : ICasparserRunner
    {
        public Func<byte[], string?, CancellationToken, Task<string>> Handler { get; set; } =
            (_, _, _) => throw new InvalidOperationException("Handler not set.");

        public Task<string> ParseCasPdfAsync(
            byte[] pdfBytes,
            string? configuredPythonPath,
            CancellationToken cancellationToken) =>
            Handler(pdfBytes, configuredPythonPath, cancellationToken);
    }

    [Fact]
    public async Task Upload_parse_commit_dedupes_instruments_across_months_and_undo_cleans_snapshots()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var fakeRunner = new FakeCasparserRunner();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.AddSingleton<ICasparserRunner>(fakeRunner);
            });
        await harness.UnlockAsync();

        var investmentAccountId = await CreateInvestmentAccountAsync(harness);

        fakeRunner.Handler = (_, _, _) => Task.FromResult(BuildCasJson(
            periodFrom: "01-Oct-2026",
            periodTo: "31-Oct-2026",
            mfUnits: "100.00",
            mfNav: "90.00",
            mfCost: "7500.00",
            mfValue: "9000.00",
            stockPrice: "1300.00",
            stockValue: "13000.00"));

        var octDocId = await UploadParseAndCommitAsync(
            harness,
            "cas-oct.pdf",
            BuildMinimalSyntheticCasPdf("OCT-2026"),
            investmentAccountId);

        fakeRunner.Handler = (_, _, _) => Task.FromResult(BuildCasJson(
            periodFrom: "01-Nov-2026",
            periodTo: "30-Nov-2026",
            mfUnits: "110.00",
            mfNav: "95.00",
            mfCost: "8500.00",
            mfValue: "10450.00",
            stockPrice: "1400.00",
            stockValue: "14000.00"));

        var novDocId = await UploadParseAndCommitAsync(
            harness,
            "cas-nov.pdf",
            BuildMinimalSyntheticCasPdf("NOV-2026"),
            investmentAccountId);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            // Instruments deduplicated by ISIN (1 MF + 1 Stock + 1 Bond + 1 NPS = 4).
            var instruments = await db.Instruments.AsNoTracking().ToListAsync();
            instruments.Count.ShouldBe(4);
            instruments.Count(i => i.Kind == InstrumentKinds.Mf && i.Isin == "INF846K01DP8").ShouldBe(1);
            instruments.Count(i => i.Kind == InstrumentKinds.StockIn && i.Isin == "INE002A01018").ShouldBe(1);

            var snapshots = await db.ValuationSnapshots.AsNoTracking().ToListAsync();
            snapshots.Count.ShouldBe(8);
            snapshots.All(s => s.Origin == ValuationOrigins.Statement && s.Currency == "INR").ShouldBeTrue();

            var novMf = await db.ValuationSnapshots.AsNoTracking()
                .SingleAsync(s => s.DocumentId == novDocId && s.AsOf == new DateOnly(2026, 11, 30) && s.CostInr == 8500.00m);
            novMf.Units.ShouldBe(110.00m);
            novMf.Price.ShouldBe(95.00m);
            novMf.ValueInr.ShouldBe(10450.00m);

            var stockId = instruments.Single(i => i.Kind == InstrumentKinds.StockIn).Id;
            var novStock = await db.ValuationSnapshots.AsNoTracking()
                .SingleAsync(s => s.DocumentId == novDocId && s.InstrumentId == stockId);
            novStock.CostInr.ShouldBeNull();
            novStock.ValueInr.ShouldBe(14000.00m);

            (await db.StatementPeriods.CountAsync(p => p.AccountId == investmentAccountId)).ShouldBe(2);
        }

        // Undo November CAS and verify October snapshots remain untouched.
        using (var undoResp = await harness.Client.PostAsync($"/api/documents/{novDocId}/undo", null))
        {
            undoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.ValuationSnapshots.CountAsync(s => s.DocumentId == novDocId)).ShouldBe(0);
            (await db.ValuationSnapshots.CountAsync(s => s.DocumentId == octDocId)).ShouldBe(4);
            (await db.StatementPeriods.CountAsync(p => p.DocumentId == novDocId)).ShouldBe(0);
            (await db.StatementPeriods.CountAsync(p => p.DocumentId == octDocId)).ShouldBe(1);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Runner_failure_rejects_document_with_cas_parse_failed()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var fakeRunner = new FakeCasparserRunner
        {
            Handler = (_, _, _) => throw new CasparserException(
                "cas_parse_failed",
                "Python executable for CDSL CAS parsing is not configured or could not be found. Set it in Settings."),
        };

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.AddSingleton<ICasparserRunner>(fakeRunner);
            });
        await harness.UnlockAsync();

        var (docId, jobId) = await UploadAsync(harness, "cas-fail.pdf", BuildMinimalSyntheticCasPdf("FAIL"));
        var runner = harness.Services.GetRequiredService<JobRunner>();
        await runner.ProcessNextPendingJobAsync();

        var job = await harness.Client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}");
        job.GetProperty("status").GetString().ShouldBe(JobStatuses.Failed);
        job.GetProperty("errorCode").GetString().ShouldBe("cas_parse_failed");

        var doc = await harness.Client.GetFromJsonAsync<JsonElement>($"/api/documents/{docId}");
        doc.GetProperty("status").GetString().ShouldBe(DocumentStatuses.Rejected);
        doc.GetProperty("rejectCode").GetString().ShouldBe("cas_parse_failed");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task CasparserRunner_cleans_up_temp_files_on_missing_python_and_error_exit()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "truetally_cas_runner_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["TrueTally:DataDirectory"] = tempRoot,
                })
                .Build();
            var runner = new CasparserRunner(config, new LoggerConfiguration().CreateLogger());

            var exMissing = await Should.ThrowAsync<CasparserException>(() =>
                runner.ParseCasPdfAsync([1, 2, 3], Path.Combine(tempRoot, "missing-python.exe"), CancellationToken.None));
            exMissing.Code.ShouldBe("cas_parse_failed");

            // If a local python executable exists, verify the real bridge script cleans up temp PDF on invalid bytes.
            var pythonPath = FindLocalPython();
            if (pythonPath is not null)
            {
                var exInvalid = await Should.ThrowAsync<CasparserException>(() =>
                    runner.ParseCasPdfAsync(Encoding.ASCII.GetBytes("%PDF-1.4 invalid"), pythonPath, CancellationToken.None));
                exInvalid.Code.ShouldBe("cas_parse_failed");

                var tmpDir = Path.Combine(tempRoot, "tmp");
                Directory.Exists(tmpDir).ShouldBeTrue();
                Directory.GetFiles(tmpDir).ShouldBeEmpty();
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static string? FindLocalPython()
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), OperatingSystem.IsWindows() ? "python.exe" : "python3");
            if (File.Exists(candidate) && !candidate.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task<int> CreateInvestmentAccountAsync(ApiTestHostHarness harness)
    {
        using var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Investment,
            name = "CDSL Demat",
            institution = Institutions.Cdsl,
            openingDate = "2026-04-01",
            openingBalance = "0.00",
            isSpendingAccount = false,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var account = await resp.Content.ReadFromJsonAsync<AccountDto>();
        account.ShouldNotBeNull();
        return account.Id;
    }

    private static async Task<(int DocId, int JobId)> UploadAsync(
        ApiTestHostHarness harness,
        string filename,
        byte[] pdfBytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(pdfBytes), "files", filename);
        form.Add(new StringContent(DocTypes.CdslCas), "docType");

        using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
        uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var uploadResults = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
        uploadResults.ShouldNotBeNull();
        uploadResults.Count.ShouldBe(1);
        uploadResults[0].Outcome.ShouldBe("queued");
        return (uploadResults[0].DocumentId!.Value, uploadResults[0].JobId!.Value);
    }

    private static async Task<int> UploadParseAndCommitAsync(
        ApiTestHostHarness harness,
        string filename,
        byte[] pdfBytes,
        int accountId)
    {
        var (docId, jobId) = await UploadAsync(harness, filename, pdfBytes);
        var job = await harness.Client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}");
        job.GetProperty("kind").GetString().ShouldBe(JobKinds.CasParse);

        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{docId}/preview");
        preview.ShouldNotBeNull();
        preview.DocType.ShouldBe(DocTypes.CdslCas);
        preview.Sections.Count.ShouldBe(1);
        preview.Sections[0].TotalLines.ShouldBe(4);
        preview.Lines.Count.ShouldBe(4);

        using var commitResp = await harness.Client.PostAsJsonAsync(
            $"/api/documents/{docId}/commit",
            new { accountId, sectionIndex = 0 });
        commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await commitResp.Content.ReadFromJsonAsync<ImportResultDto>();
        result.ShouldNotBeNull();
        result.Status.ShouldBe(DocumentStatuses.Committed);
        result.LinesAdded.ShouldBe(4);

        return docId;
    }

    private static string BuildCasJson(
        string periodFrom,
        string periodTo,
        string mfUnits,
        string mfNav,
        string mfCost,
        string mfValue,
        string stockPrice,
        string stockValue) =>
        $$"""
        {
          "file_type": "CDSL",
          "statement_period": { "from": "{{periodFrom}}", "to": "{{periodTo}}" },
          "parse_warning_count": 0,
          "accounts": [
            {
              "type": "cdsl",
              "balance": "100000.00",
              "folios": 1,
              "mutual_funds": [
                {
                  "isin": "INF846K01DP8",
                  "amfi": "120503",
                  "name": "Axis ELSS Tax Saver Direct Growth",
                  "balance": "{{mfUnits}}",
                  "nav": "{{mfNav}}",
                  "total_cost": "{{mfCost}}",
                  "value": "{{mfValue}}"
                }
              ],
              "equities": [
                {
                  "isin": "INE002A01018",
                  "symbol": "RELIANCE",
                  "name": "Reliance Industries Ltd",
                  "num_shares": "10",
                  "price": "{{stockPrice}}",
                  "value": "{{stockValue}}"
                }
              ],
              "bonds": [
                {
                  "isin": "IN0020230085",
                  "name": "7.18% GOI 2033",
                  "num_bonds": "5",
                  "face_value": "1000.00",
                  "market_price": "1010.25",
                  "value": "5051.25"
                }
              ]
            }
          ],
          "nps": {
            "value": "25000.00",
            "schemes": [
              {
                "scheme": "HDFC Pension Fund Scheme E",
                "tier": "Tier I",
                "asset_class": "E",
                "units": "500.00",
                "nav": "50.00",
                "value": "25000.00"
              }
            ]
          }
        }
        """;

    private static byte[] BuildMinimalSyntheticCasPdf(string tag)
    {
        var content = $"%PDF-1.4\n% Synthetic CDSL CAS {tag}\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n2 0 obj << /Type /Pages /Kids [] /Count 0 >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n";
        return Encoding.ASCII.GetBytes(content);
    }
}
