using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Hosting;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;
using TrueTally.Importers;

namespace TrueTally.Api.Tasks;

/// <summary>
/// Populates realistic fake accounts and committed SBI fixture statements in LocalDB for development UI work (S1-17, S2-10).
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

    private static readonly string[] FixtureFileNames = ["sbi-01.words.json", "sbi-02.words.json"];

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
        new(
            Name: "SBI Secondary (Dev)",
            Kind: AccountKinds.Savings,
            Institution: Institutions.Sbi,
            MaskedIdentifier: "2137",
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: 1565.14m,
            IsSpendingAccount: false,
            StatementDueDay: null),
        new(
            Name: "SBI Loan (Dev)",
            Kind: AccountKinds.Loan,
            Institution: Institutions.Sbi,
            MaskedIdentifier: "8411",
            Currency: "INR",
            OpeningDate: DefaultOpeningDate,
            OpeningBalance: -166544.10m,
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

        var accountsByName = await db.Accounts
            .ToDictionaryAsync(static a => a.Name, StringComparer.OrdinalIgnoreCase, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var createdAccounts = new List<(int Id, string Kind)>();
        var skippedAccounts = 0;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var seed in AccountsToSeed)
        {
            if (accountsByName.ContainsKey(seed.Name))
            {
                skippedAccounts++;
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

            accountsByName[seed.Name] = account;
            createdAccounts.Add((account.Id, account.Kind));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var fixturesImported = await ImportCommittedSbiFixturesAsync(db, accountsByName, now, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        foreach (var (id, kind) in createdAccounts)
        {
            logger.Information(
                "Event {EventCode} account {AccountId} kind {AccountKind}",
                LogEvents.AccountCreated,
                id,
                kind);
        }

        foreach (var fixture in fixturesImported)
        {
            logger.Information(
                "Event {EventCode} document {DocumentId} account {AccountId} added {LinesAdded} existing {LinesAlreadyPresent}",
                LogEvents.DocumentCommitted,
                fixture.DocumentId,
                fixture.PrimaryAccountId,
                fixture.LinesAdded,
                fixture.LinesAlreadyPresent);
        }

        await Console.Out.WriteLineAsync(
            $"Development seed complete: {createdAccounts.Count} account(s) created, {skippedAccounts} already present, {fixturesImported.Count} fixture document(s) imported.")
            .ConfigureAwait(false);

        return 0;
    }

    private sealed record SeededFixtureResult(int DocumentId, int PrimaryAccountId, int LinesAdded, int LinesAlreadyPresent);

    private async Task<List<SeededFixtureResult>> ImportCommittedSbiFixturesAsync(
        TrueTallyDbContext db,
        IReadOnlyDictionary<string, AccountEntity> accountsByName,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var fixturesDir = LocateSbiFixturesDirectory();
        if (fixturesDir is null)
        {
            return [];
        }

        var systemContext = await StatementImportDataOperations
            .LoadDerivedSystemContextAsync(db, cancellationToken)
            .ConfigureAwait(false);
        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);
        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);
        var counterpartiesById = await db.Counterparties
            .AsNoTracking()
            .ToDictionaryAsync(static cp => cp.Id, cancellationToken)
            .ConfigureAwait(false);

        var primarySavings = accountsByName["SBI Savings (Dev)"];
        var secondarySavings = accountsByName["SBI Secondary (Dev)"];
        var loanAccount = accountsByName["SBI Loan (Dev)"];

        var results = new List<SeededFixtureResult>();

        foreach (var fileName in FixtureFileNames)
        {
            var fullPath = Path.Combine(fixturesDir, fileName);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var sha256 = SHA256.HashData(bytes);

            var alreadyExists = await db.SourceDocuments
                .AsNoTracking()
                .AnyAsync(d => d.Sha256 == sha256, cancellationToken)
                .ConfigureAwait(false);
            if (alreadyExists)
            {
                continue;
            }

            var wordDoc = WordDocumentJson.ReadFromFile(fullPath);
            var parsed = SbiStatementParser.Parse(wordDoc);

            var sourceDoc = new SourceDocumentEntity
            {
                Sha256 = sha256,
                DocType = parsed.DocType,
                AccountId = primarySavings.Id,
                OriginalFilename = fileName,
                SizeBytes = bytes.Length,
                PageCount = (short)Math.Min(parsed.PageCount, short.MaxValue),
                Status = DocumentStatuses.Committed,
                ParserName = parsed.ParserName,
                ParserVersion = parsed.ParserVersion,
                ReceivedAt = now,
                CommittedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.SourceDocuments.Add(sourceDoc);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.SourceDocumentContents.Add(new SourceDocumentContentEntity
            {
                SourceDocumentId = sourceDoc.Id,
                Content = bytes,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var totalAdded = 0;
            var totalExisting = 0;
            var assignedAccountIds = new HashSet<int>();

            foreach (var section in parsed.Sections)
            {
                AccountEntity? targetAccount = null;
                if (section.HasTransactionTable)
                {
                    targetAccount = ResolveTargetAccountForSection(
                        section,
                        primarySavings,
                        secondarySavings,
                        loanAccount,
                        assignedAccountIds);
                    if (targetAccount is not null)
                    {
                        assignedAccountIds.Add(targetAccount.Id);
                    }
                }

                var stagedSection = new StagedStatementSectionEntity
                {
                    DocumentId = sourceDoc.Id,
                    SectionIndex = section.SectionIndex,
                    AccountType = section.AccountType,
                    IsLiability = section.IsLiabilityAccount,
                    MaskedAccountNumber = section.MaskedAccountNumber,
                    MaskedLast4 = section.MaskedLast4,
                    MatchedAccountId = targetAccount?.Id,
                    PeriodStart = section.PeriodStart,
                    PeriodEnd = section.PeriodEnd,
                    OpeningBalance = section.OpeningBalance.Amount,
                    ClosingBalance = section.ClosingBalance.Amount,
                    CreatedAt = now,
                };
                db.StagedStatementSections.Add(stagedSection);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                foreach (var parsedLine in section.Lines)
                {
                    db.StagedStatementLines.Add(new StagedStatementLineEntity
                    {
                        SectionId = stagedSection.Id,
                        DocumentId = sourceDoc.Id,
                        LineIndex = parsedLine.LineIndex,
                        PostingDate = parsedLine.PostingDate,
                        ValueDate = parsedLine.ValueDate,
                        Amount = parsedLine.Amount.Amount,
                        Direction = parsedLine.Direction,
                        Reference = parsedLine.Reference,
                        Occurrence = parsedLine.Occurrence,
                        Description = parsedLine.Description,
                        RunningBalance = parsedLine.RunningBalance.Amount,
                        Channel = parsedLine.Channel,
                        UpiKind = parsedLine.UpiKind,
                        CounterpartyName = parsedLine.CounterpartyName,
                        CounterpartyVpa = parsedLine.CounterpartyVpa,
                        CounterpartyBank = parsedLine.CounterpartyBank,
                        Page = parsedLine.Page,
                        RowOnPage = parsedLine.RowOnPage,
                        CreatedAt = now,
                    });
                }

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                if (targetAccount is null || !section.HasTransactionTable)
                {
                    continue;
                }

                var existingLinesMap = await db.StatementLines
                    .AsNoTracking()
                    .Where(l => l.AccountId == targetAccount.Id)
                    .ToDictionaryAsync(static l => l.LineKey, cancellationToken)
                    .ConfigureAwait(false);

                var savingsRowCounter = 0;

                foreach (var parsedLine in section.Lines)
                {
                    var lineKey = LineKey.Compute(
                        targetAccount.Id,
                        parsedLine.PostingDate,
                        parsedLine.Amount,
                        parsedLine.Direction,
                        parsedLine.Reference,
                        parsedLine.Occurrence);

                    if (existingLinesMap.TryGetValue(lineKey, out var existingLine))
                    {
                        totalExisting++;
                        db.StatementLineSources.Add(new StatementLineSourceEntity
                        {
                            StatementLineId = existingLine.Id,
                            DocumentId = sourceDoc.Id,
                            Page = parsedLine.Page,
                            RowOnPage = parsedLine.RowOnPage,
                            CreatedAt = now,
                        });
                        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    var newLine = new StatementLineEntity
                    {
                        AccountId = targetAccount.Id,
                        LineKey = lineKey,
                        PostingDate = parsedLine.PostingDate,
                        ValueDate = parsedLine.ValueDate,
                        Amount = parsedLine.Amount.Amount,
                        Direction = parsedLine.Direction,
                        Currency = targetAccount.Currency,
                        Reference = parsedLine.Reference,
                        Occurrence = parsedLine.Occurrence,
                        Description = parsedLine.Description,
                        RunningBalance = parsedLine.RunningBalance.Amount,
                        Channel = parsedLine.Channel,
                        UpiKind = parsedLine.UpiKind,
                        CounterpartyName = parsedLine.CounterpartyName,
                        CounterpartyVpa = parsedLine.CounterpartyVpa,
                        CounterpartyBank = parsedLine.CounterpartyBank,
                        ParserName = parsed.ParserName,
                        ParserVersion = parsed.ParserVersion,
                        FirstDocumentId = sourceDoc.Id,
                        CreatedAt = now,
                    };

                    db.StatementLines.Add(newLine);
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    existingLinesMap[lineKey] = newLine;

                    db.StatementLineSources.Add(new StatementLineSourceEntity
                    {
                        StatementLineId = newLine.Id,
                        DocumentId = sourceDoc.Id,
                        Page = parsedLine.Page,
                        RowOnPage = parsedLine.RowOnPage,
                        CreatedAt = now,
                    });
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                    LabelEntity? seedLabel = null;
                    if (targetAccount.Id == primarySavings.Id)
                    {
                        seedLabel = CreateRealisticDevLabel(newLine, savingsRowCounter++, now);
                        if (seedLabel is not null)
                        {
                            db.Labels.Add(seedLabel);
                            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }

                    var deriveInput = LineLabelService.BuildDeriveInputFromLabel(
                        newLine,
                        targetAccount.Kind,
                        seedLabel,
                        [],
                        categoriesById,
                        accountsById,
                        counterpartiesById,
                        systemContext);

                    var builtEntry = StatementLineDeriver.Derive(deriveInput);
                    await StatementImportDataOperations
                        .InsertPostedDerivedEntryAsync(db, builtEntry, now, cancellationToken)
                        .ConfigureAwait(false);

                    totalAdded++;
                }

                db.StatementPeriods.Add(new StatementPeriodEntity
                {
                    AccountId = targetAccount.Id,
                    DocumentId = sourceDoc.Id,
                    PeriodStart = section.PeriodStart,
                    PeriodEnd = section.PeriodEnd,
                    OpeningBalance = section.SignedOpeningBalance.Amount,
                    ClosingBalance = section.SignedClosingBalance.Amount,
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            results.Add(new SeededFixtureResult(sourceDoc.Id, primarySavings.Id, totalAdded, totalExisting));
        }

        return results;
    }

    private static AccountEntity? ResolveTargetAccountForSection(
        ParsedStatementSection section,
        AccountEntity primarySavings,
        AccountEntity secondarySavings,
        AccountEntity loanAccount,
        HashSet<int> alreadyAssignedAccountIds)
    {
        if (section.IsLiabilityAccount)
        {
            return alreadyAssignedAccountIds.Contains(loanAccount.Id) ? null : loanAccount;
        }

        if (!alreadyAssignedAccountIds.Contains(primarySavings.Id))
        {
            return primarySavings;
        }

        return !alreadyAssignedAccountIds.Contains(secondarySavings.Id) ? secondarySavings : null;
    }

    private static LabelEntity? CreateRealisticDevLabel(
        StatementLineEntity line,
        int rowIndex,
        DateTimeOffset now)
    {
        if (line.Direction == LineDirections.Credit)
        {
            var categoryId = line.Channel == Channels.Interest ? 4 : line.Amount >= 10000m ? 3 : 7;
            return new LabelEntity
            {
                AccountId = line.AccountId,
                LineKey = line.LineKey,
                EntryKind = EntryKinds.Income,
                CategoryId = categoryId,
                Bucket = Buckets.None,
                Source = LabelSources.Manual,
                CreatedAt = now,
                UpdatedAt = now,
            };
        }

        // Leave every 4th debit row unlabelled so Spending / Lines views exercise Unlabelled filtering & share %.
        if (rowIndex % 4 == 3)
        {
            return null;
        }

        if (line.Channel == Channels.Atm)
        {
            return new LabelEntity
            {
                AccountId = line.AccountId,
                LineKey = line.LineKey,
                EntryKind = EntryKinds.Spend,
                CategoryId = 30, // Cash, not itemised
                Source = LabelSources.Manual,
                CreatedAt = now,
                UpdatedAt = now,
            };
        }

        if (line.Channel == Channels.Ach && rowIndex % 2 == 0)
        {
            return new LabelEntity
            {
                AccountId = line.AccountId,
                LineKey = line.LineKey,
                EntryKind = EntryKinds.Investment,
                Source = LabelSources.Manual,
                CreatedAt = now,
                UpdatedAt = now,
            };
        }

        int[] sampleCategories = [11, 12, 22, 15, 26, 24];
        var chosenCategory = sampleCategories[rowIndex % sampleCategories.Length];
        return new LabelEntity
        {
            AccountId = line.AccountId,
            LineKey = line.LineKey,
            EntryKind = EntryKinds.Spend,
            CategoryId = chosenCategory,
            Source = LabelSources.Manual,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private string? LocateSbiFixturesDirectory()
    {
        string[] roots = [hostEnvironment.ContentRootPath, AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        foreach (var start in roots.Where(static r => !string.IsNullOrWhiteSpace(r)))
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", "sbi");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }
}
