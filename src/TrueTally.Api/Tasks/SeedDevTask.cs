using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Hosting;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Tasks;

/// <summary>
/// Populates realistic fake accounts in LocalDB for development UI work (S1-17).
/// </summary>
public sealed class SeedDevTask(
    IConfiguration configuration,
    IHostEnvironment hostEnvironment,
    IServiceProvider serviceProvider,
    TimeProvider timeProvider,
    Serilog.ILogger logger) : ITrueTallyTask
{
    public string Name => "seed-dev";

    private sealed record DevSeedAccount(
        string Name,
        string Kind,
        string Institution,
        string? MaskedIdentifier,
        string Currency,
        DateOnly OpeningDate,
        decimal OpeningBalance,
        bool IsSpendingAccount,
        byte? StatementDueDay);

    private static readonly DateOnly DefaultOpeningDate = new(2026, 4, 1);

    private static readonly DevSeedAccount[] AccountsToSeed =
    [
        new(
            Name: "SBI Savings (Dev)",
            Kind: AccountKinds.Savings,
            Institution: Institutions.Sbi,
            MaskedIdentifier: "1042",
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: 45000.00m,
            IsSpendingAccount: true,
            StatementDueDay: null),
        new(
            Name: "Axis Savings (Dev)",
            Kind: AccountKinds.Savings,
            Institution: Institutions.Axis,
            MaskedIdentifier: "2084",
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: 28500.00m,
            IsSpendingAccount: true,
            StatementDueDay: null),
        new(
            Name: "Axis Card (Dev)",
            Kind: AccountKinds.CreditCard,
            Institution: Institutions.Axis,
            MaskedIdentifier: "9012",
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: -6250.00m,
            IsSpendingAccount: true,
            StatementDueDay: 18),
        new(
            Name: "Cash (Dev)",
            Kind: AccountKinds.Cash,
            Institution: Institutions.Self,
            MaskedIdentifier: null,
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: 2500.00m,
            IsSpendingAccount: false,
            StatementDueDay: null),
    ];

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            await Console.Error.WriteLineAsync("Database connection string is not configured.")
                .ConfigureAwait(false);
            return 1;
        }

        // Enforce LocalDB even if invoked outside Development/Test.
        LocalDbGuard.EnsureLocalDb(connectionString);

        if (!hostEnvironment.IsDevelopment()
            && !string.Equals(hostEnvironment.EnvironmentName, "Test", StringComparison.OrdinalIgnoreCase))
        {
            await Console.Error.WriteLineAsync("seed-dev may only run in Development or Test environments.")
                .ConfigureAwait(false);
            return 1;
        }

        var dbFactory = serviceProvider.GetService<IDbContextFactory<TrueTallyDbContext>>();
        if (dbFactory is null)
        {
            await Console.Error.WriteLineAsync("Database context factory is not registered.")
                .ConfigureAwait(false);
            return 1;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        var existingNames = (await db.Accounts
            .AsNoTracking()
            .Select(static a => a.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = timeProvider.GetUtcNow();
        var createdAccounts = new List<(int Id, string Kind)>();
        var skipped = 0;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var seed in AccountsToSeed)
        {
            if (existingNames.Contains(seed.Name))
            {
                skipped++;
                continue;
            }

            var account = new AccountEntity
            {
                Kind = seed.Kind,
                Name = seed.Name,
                Institution = seed.Institution,
                MaskedIdentifier = seed.MaskedIdentifier,
                Currency = seed.Currency,
                OpeningDate = seed.OpeningDate,
                OpeningBalance = seed.OpeningBalance,
                IsSpendingAccount = seed.IsSpendingAccount,
                StatementDueDay = seed.StatementDueDay,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.Accounts.Add(account);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var openingBalance = Money.FromDecimal(seed.OpeningBalance);
            if (!openingBalance.IsZero)
            {
                await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                    db,
                    account,
                    openingBalance,
                    description: "Opening balance",
                    now,
                    cancellationToken).ConfigureAwait(false);
            }

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.System,
                Action = "account.create",
                SubjectTable = "accounts",
                SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                BeforeJson = null,
                AfterJson = JsonSerializer.Serialize(new
                {
                    account.Id,
                    account.Kind,
                    account.Currency,
                    account.OpeningBalance,
                }),
                CreatedAt = now,
            });

            createdAccounts.Add((account.Id, account.Kind));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        foreach (var (id, kind) in createdAccounts)
        {
            logger.Information(
                "Event {EventCode} account {AccountId} kind {AccountKind}",
                LogEvents.AccountCreated,
                id,
                kind);
        }

        await Console.Out.WriteLineAsync(
            $"Development seed complete: {createdAccounts.Count} account(s) created, {skipped} already present.")
            .ConfigureAwait(false);

        return 0;
    }
}
