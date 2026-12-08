using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Hosting;
using TrueTally.Api.Logging;
using TrueTally.Api.Tasks;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;

namespace TrueTally.Api.Tests.Tasks;

public sealed class SeedDevTaskTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "truetally_seed_dev_tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logDir;
    private readonly string _dataDir;

    public SeedDevTaskTests()
    {
        _logDir = Path.Combine(_tempRoot, "logs");
        _dataDir = Path.Combine(_tempRoot, "data");
        Directory.CreateDirectory(_logDir);
        Directory.CreateDirectory(_dataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task SeedDev_creates_expected_fake_accounts_and_opening_balance_entries_in_localdb_and_is_idempotent()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeEmptyDatabaseWithoutMigrationsAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var sink = new CapturingLogSink();
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            EnvironmentName = Environments.Development,
            ContentRootPath = ApiTestHostHarness.LocateApiProjectDirectory(),
            TimeProvider = clock,
        };

        string[] args =
        [
            "--task", "seed-dev",
            $"--ConnectionStrings:Default={dbOwner.ConnectionString}",
            $"--TrueTally:LogDirectory={_logDir}",
            $"--TrueTally:DataDirectory={_dataDir}",
        ];

        var firstExit = await TrueTallyApiHost.RunAsync(args, options);
        firstExit.ShouldBe(0);

        // Running a second time is a safe no-op for already-seeded accounts.
        clock.Advance(TimeSpan.FromMinutes(1));
        var secondExit = await TrueTallyApiHost.RunAsync(args, options);
        secondExit.ShouldBe(0);

        await using (var db = dbOwner.CreateContext())
        {
            var nonClearingAccounts = await db.Accounts
                .AsNoTracking()
                .Where(static a => a.Kind != AccountKinds.Clearing)
                .OrderBy(static a => a.Id)
                .ToListAsync();

            nonClearingAccounts.Count.ShouldBe(4);
            nonClearingAccounts.ShouldContain(a => a.Kind == AccountKinds.Savings && a.Institution == Institutions.Sbi && a.OpeningBalance == 45000.00m);
            nonClearingAccounts.ShouldContain(a => a.Kind == AccountKinds.Savings && a.Institution == Institutions.Axis && a.OpeningBalance == 28500.00m);
            nonClearingAccounts.ShouldContain(a => a.Kind == AccountKinds.CreditCard && a.Institution == Institutions.Axis && a.OpeningBalance == -6250.00m && a.StatementDueDay == 18);
            nonClearingAccounts.ShouldContain(a => a.Kind == AccountKinds.Cash && a.Institution == Institutions.Self && a.OpeningBalance == 2500.00m);

            var openingEntries = await db.Entries
                .AsNoTracking()
                .Where(static e => e.Kind == EntryKinds.OpeningBalance)
                .ToListAsync();
            openingEntries.Count.ShouldBe(4);
            openingEntries.ShouldAllBe(e => e.Posted);

            foreach (var entry in openingEntries)
            {
                var postings = await db.Postings
                    .AsNoTracking()
                    .Where(p => p.EntryId == entry.Id)
                    .ToListAsync();
                postings.Count.ShouldBe(2);
                postings.Sum(static p => p.Amount).ShouldBe(0.00m);
            }
        }

        // Verify the dev API serves the seeded accounts with balances computed from postings.
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            existingTempRoot: _tempRoot);
        await harness.UnlockAsync();

        var apiAccounts = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts");
        apiAccounts.ShouldNotBeNull();
        apiAccounts.Count.ShouldBe(7); // 3 clearing + 4 seeded
        apiAccounts.Single(a => a.Name == "SBI Savings (Dev)").Balance.ShouldBe("45000.00");
        apiAccounts.Single(a => a.Name == "Axis Savings (Dev)").Balance.ShouldBe("28500.00");
        apiAccounts.Single(a => a.Name == "Axis Card (Dev)").Balance.ShouldBe("-6250.00");
        apiAccounts.Single(a => a.Name == "Cash (Dev)").Balance.ShouldBe("2500.00");

        sink.Entries.Count(e => e.EventCode == LogEvents.AccountCreated).ShouldBe(4);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskStarted);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskCompleted);
        sink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.HostStarted);

        string[] forbiddenLogLiterals =
        [
            "SBI Savings (Dev)",
            "Axis Savings (Dev)",
            "Axis Card (Dev)",
            "Cash (Dev)",
            "45000.00",
            "28500.00",
            "-6250.00",
            "2500.00",
        ];
        LogScan.AssertClean(sink, forbiddenLogLiterals);
        LogScan.AssertClean(harness.LogSink, forbiddenLogLiterals);
    }

    [Theory]
    [InlineData(@"Server=.\TRUETALLY;Database=TrueTally;Integrated Security=true;TrustServerCertificate=true", "Development")]
    [InlineData(@"Server=.\TRUETALLY;Database=TrueTally;Integrated Security=true;TrustServerCertificate=true", "Production")]
    [InlineData("Server=localhost;Database=TrueTally;Integrated Security=true", "Development")]
    [InlineData("Server=127.0.0.1;Database=TrueTally;Integrated Security=true", "Production")]
    public async Task SeedDev_refuses_non_localdb_connection_string(string connectionString, string environmentName)
    {
        var sink = new CapturingLogSink();
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            EnvironmentName = environmentName,
            ContentRootPath = ApiTestHostHarness.LocateApiProjectDirectory(),
        };

        var exitCode = await TrueTallyApiHost.RunAsync(
            [
                "--task", "seed-dev",
                $"--ConnectionStrings:Default={connectionString}",
                $"--TrueTally:LogDirectory={_logDir}",
                $"--TrueTally:DataDirectory={_dataDir}",
            ],
            options);

        exitCode.ShouldNotBe(0);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskFailed);
        sink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.HostStarted);
        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task SeedDev_direct_execution_enforces_localdb_environment_and_configured_connection()
    {
        using var logger = TrueTallyLogging.CreateLogger(_logDir);
        var services = new ServiceCollection().BuildServiceProvider();

        // Non-LocalDB connection string is rejected by LocalDbGuard even when called directly.
        var badCsConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = @"Server=.\TRUETALLY;Database=TrueTally;Integrated Security=true",
            })
            .Build();
        var badCsTask = new SeedDevTask(
            badCsConfig,
            new StubHostEnvironment(Environments.Development),
            services,
            TimeProvider.System,
            logger);

        await Should.ThrowAsync<InvalidOperationException>(
            () => badCsTask.ExecuteAsync([], CancellationToken.None));

        // Missing connection string exits non-zero cleanly.
        var emptyConfig = new ConfigurationBuilder().Build();
        var emptyTask = new SeedDevTask(
            emptyConfig,
            new StubHostEnvironment(Environments.Development),
            services,
            TimeProvider.System,
            logger);
        (await emptyTask.ExecuteAsync([], CancellationToken.None)).ShouldNotBe(0);

        // Production environment is refused even if connection string points to LocalDB.
        var localDbConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = LocalDbGuard.BuildLocalDbConnectionString("TrueTally_Ignored"),
            })
            .Build();
        var prodTask = new SeedDevTask(
            localDbConfig,
            new StubHostEnvironment(Environments.Production),
            services,
            TimeProvider.System,
            logger);
        (await prodTask.ExecuteAsync([], CancellationToken.None)).ShouldNotBe(0);
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "TrueTally.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
