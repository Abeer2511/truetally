using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Serilog.Extensions.Logging;
using Shouldly;
using TrueTally.Api.Logging;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Tests.Logging;

public sealed partial class LoggingAndLogScanTests : IDisposable
{
    private readonly string _tempLogDir = Path.Combine(
        Path.GetTempPath(),
        "truetally_log_tests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempLogDir))
        {
            Directory.Delete(_tempLogDir, recursive: true);
        }
    }

    [Fact]
    public void LogEvents_catalogue_contains_unique_snake_case_codes()
    {
        LogEvents.All.ShouldNotBeEmpty();
        LogEvents.All.Distinct(StringComparer.Ordinal).Count().ShouldBe(LogEvents.All.Count);

        foreach (var code in LogEvents.All)
        {
            EventCodeRegex().IsMatch(code).ShouldBeTrue($"Event code '{code}' must match 'area.snake_case'.");
        }
    }

    [Fact]
    public void Deliberately_logging_a_fake_vpa_fails_log_scan()
    {
        var sink = new CapturingLogSink();
        using var logger = TrueTallyLogging.CreateLogger(_tempLogDir, sink);

        logger.Information("Event {EventCode} matched {Vpa}", LogEvents.DocumentParsed, "alice.pay@okaxis");

        var scan = LogScan.Scan(sink);
        scan.IsClean.ShouldBeFalse();
        scan.Violations.ShouldContain(v => v.Rule == "Vpa" && v.EventCode == LogEvents.DocumentParsed);
        Should.Throw<InvalidOperationException>(() => LogScan.AssertClean(sink));
    }

    [Theory]
    [InlineData("ABCDE1234F", "Pan")]
    [InlineData("9876543210", "Phone")]
    [InlineData("+91 98765-43210", "Phone")]
    [InlineData("123456789012", "AccountOrCardNumber")]
    [InlineData("4111 2222 3333 4444", "AccountOrCardNumber")]
    [InlineData("4111-2222-3333-4444", "AccountOrCardNumber")]
    [InlineData("owner.test@example.com", "Email")]
    [InlineData("merchant@okicici", "Vpa")]
    public void LogScan_detects_all_forbidden_patterns(string sensitiveValue, string expectedRule)
    {
        var sink = new CapturingLogSink();
        using var logger = TrueTallyLogging.CreateLogger(_tempLogDir, sink);

        logger.Information("Event {EventCode} leaked {Value}", LogEvents.JobFailed, sensitiveValue);

        var scan = LogScan.Scan(sink);
        scan.IsClean.ShouldBeFalse();
        scan.Violations.ShouldContain(v => v.Rule == expectedRule);
    }

    [Fact]
    public void LogScan_detects_supplied_fixture_description_strings()
    {
        var sink = new CapturingLogSink();
        using var logger = TrueTallyLogging.CreateLogger(_tempLogDir, sink);

        string[] fixtureDescriptions = ["UPI/DR/REF999/SWIGGY ORDER", "ACHDr MANDATE ACME CORP"];
        logger.Information("Event {EventCode} line {Line}", LogEvents.DocumentRejected, "upi/dr/ref999/swiggy order");

        var scan = LogScan.Scan(sink, fixtureDescriptions);
        scan.IsClean.ShouldBeFalse();
        scan.Violations.ShouldContain(v => v.Rule == "ForbiddenLiteral");
    }

    [Fact]
    public void Normal_structured_logging_writes_compact_json_file_only_and_passes_log_scan()
    {
        var sink = new CapturingLogSink();
        var originalOut = Console.Out;
        using var capturedConsole = new StringWriter();
        Console.SetOut(capturedConsole);

        try
        {
            using (var logger = TrueTallyLogging.CreateLogger(_tempLogDir, sink))
            {
                logger.Information(
                    "Event {EventCode} doc {DocumentId} lines {LineCount} duration {DurationMs} hash {Sha256} migration {Migration}",
                    LogEvents.DocumentCommitted,
                    42,
                    128,
                    45,
                    "a3f19b8c7d6e5f4a3b2c1d0e9f8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e1f0a",
                    "20261207105046_LedgerTriggers");

                logger.Warning(
                    "Event {EventCode} check {Check} at {Location}",
                    LogEvents.DocumentRejected,
                    "running_balance",
                    "page 3, row 14");
            }
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        // File sink only (D-022): nothing emitted to stdout console
        capturedConsole.ToString().ShouldBeEmpty();

        string[] forbiddenDescriptions = ["SWIGGY INSTAMART", "alice@okaxis", "ABCDE1234F"];
        LogScan.AssertClean(sink, forbiddenDescriptions);

        var logFiles = Directory.GetFiles(_tempLogDir, "truetally-*.jsonl");
        logFiles.Length.ShouldBe(1);

        var fileLines = File.ReadAllLines(logFiles[0]);
        fileLines.Length.ShouldBe(2);
        foreach (var line in fileLines)
        {
            using var doc = JsonDocument.Parse(line);
            doc.RootElement.TryGetProperty("@t", out _).ShouldBeTrue();
            doc.RootElement.TryGetProperty("EventCode", out _).ShouldBeTrue();
        }

        LogScan.AssertClean(fileLines, forbiddenDescriptions);
    }

    [Fact]
    public async Task EfCore_sensitive_data_logging_stays_off_and_queries_pass_log_scan()
    {
        var dbName = $"tt_test_{Guid.NewGuid():N}";
        var connectionString = LocalDbGuard.BuildLocalDbConnectionString(dbName);
        LocalDbGuard.EnsureLocalDb(connectionString);

        var sink = new CapturingLogSink();
        using var serilogLogger = TrueTallyLogging.CreateLogger(_tempLogDir, sink);
        using var loggerFactory = new SerilogLoggerFactory(serilogLogger, dispose: false);

        var options = new DbContextOptionsBuilder<TrueTallyDbContext>()
            .UseSqlServer(connectionString)
            .UseLoggerFactory(loggerFactory)
            .Options;

        var coreOptions = options.FindExtension<CoreOptionsExtension>();
        coreOptions.ShouldNotBeNull();
        coreOptions.IsSensitiveDataLoggingEnabled.ShouldBeFalse();

        const string secretName = "SensitivePayee9876543210";
        const string secretVpa = "secret.payee@okaxis";
        string[] forbidden = [secretName, secretVpa];

        try
        {
            await using (var db = new TrueTallyDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.Accounts.Add(new AccountEntity
                {
                    Kind = AccountKinds.Savings,
                    Name = secretName,
                    Institution = Institutions.Sbi,
                    Currency = "INR",
                    OpeningDate = new DateOnly(2026, 11, 1),
                    OpeningBalance = 0m,
                    IsSpendingAccount = true,
                });
                await db.SaveChangesAsync();

                _ = await db.Accounts.Where(a => a.Name == secretName).ToListAsync();
            }

            LogScan.AssertClean(sink, forbidden);
        }
        finally
        {
            await using var cleanupDb = new TrueTallyDbContext(options);
            SqlConnection.ClearAllPools();
            await cleanupDb.Database.EnsureDeletedAsync();
        }
    }

    [GeneratedRegex(@"^[a-z]+\.[a-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EventCodeRegex();
}
