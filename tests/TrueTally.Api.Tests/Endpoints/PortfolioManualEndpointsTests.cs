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

namespace TrueTally.Api.Tests.Endpoints;

public sealed class PortfolioManualEndpointsTests
{
    [Fact]
    public async Task Fixed_deposits_insurance_loans_and_manual_valuations_crud_and_validation_work()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        int fdAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Fd,
            name = "SBI FD Pool",
            institution = Institutions.Sbi,
            maskedIdentifier = "5101",
            openingDate = "2026-01-01",
            maturityDate = "2027-01-01",
            openingBalance = "200000.00",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            fdAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        int loanAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Loan,
            name = "Home Loan",
            institution = Institutions.Sbi,
            maskedIdentifier = "5102",
            openingDate = "2026-01-01",
            openingBalance = "-1500000.00",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            loanAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        // Reject invalid FD (maturity before start)
        using (var badFd = await harness.Client.PostAsJsonAsync("/api/fixed-deposits", new
        {
            accountId = fdAccountId,
            kind = FixedDepositKinds.Fd,
            principalOrInstalment = "200000.00",
            annualRatePercent = "7.10",
            compounding = CompoundingFrequencies.Quarterly,
            startDate = "2026-06-01",
            maturityDate = "2026-05-01",
        }))
        {
            badFd.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Create, patch, list, delete FD
        int fdId;
        using (var createFd = await harness.Client.PostAsJsonAsync("/api/fixed-deposits", new
        {
            accountId = fdAccountId,
            kind = FixedDepositKinds.Fd,
            principalOrInstalment = "200000.00",
            annualRatePercent = "7.10",
            compounding = CompoundingFrequencies.Quarterly,
            startDate = "2026-01-01",
            maturityDate = "2027-01-01",
            maturityAmount = "214592.00",
        }))
        {
            createFd.StatusCode.ShouldBe(HttpStatusCode.Created);
            fdId = (await createFd.Content.ReadFromJsonAsync<FixedDepositDto>())!.Id;
        }

        using (var patchFd = await harness.Client.PatchAsJsonAsync($"/api/fixed-deposits/{fdId}", new
        {
            annualRatePercent = "7.35",
            maturityAmount = "215100.00",
        }))
        {
            patchFd.StatusCode.ShouldBe(HttpStatusCode.OK);
            var dto = await patchFd.Content.ReadFromJsonAsync<FixedDepositDto>();
            dto!.AnnualRatePercent.ShouldBe("7.35");
            dto.MaturityAmount.ShouldBe("215100.00");
        }

        // Insurance CRUD
        int policyId;
        using (var createPolicy = await harness.Client.PostAsJsonAsync("/api/insurance-policies", new
        {
            name = "Family Floater",
            insurer = "HDFC Ergo",
            kind = InsurancePolicyKinds.Health,
            sumAssured = "1500000.00",
            premium = "28500.00",
            frequency = PremiumFrequencies.Yearly,
            renewalDate = "2027-04-15",
        }))
        {
            createPolicy.StatusCode.ShouldBe(HttpStatusCode.Created);
            policyId = (await createPolicy.Content.ReadFromJsonAsync<InsurancePolicyDto>())!.Id;
        }

        var policies = await harness.Client.GetFromJsonAsync<List<InsurancePolicyDto>>("/api/insurance-policies");
        policies!.Count.ShouldBe(1);
        policies[0].Insurer.ShouldBe("HDFC Ergo");

        // Loan rejects non-loan account cleanly, succeeds on loan account
        using (var badLoan = await harness.Client.PostAsJsonAsync("/api/loans", new
        {
            accountId = fdAccountId,
            principal = "100000.00",
            annualRatePercent = "8.50",
            startDate = "2026-01-01",
        }))
        {
            badLoan.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        int loanId;
        using (var createLoan = await harness.Client.PostAsJsonAsync("/api/loans", new
        {
            accountId = loanAccountId,
            principal = "1500000.00",
            annualRatePercent = "8.40",
            startDate = "2026-01-01",
            emi = "35000.00",
            tenureMonths = 60,
            purpose = "Apartment",
        }))
        {
            createLoan.StatusCode.ShouldBe(HttpStatusCode.Created);
            loanId = (await createLoan.Content.ReadFromJsonAsync<LoanDto>())!.Id;
        }

        // Manual valuations: upsert whole-account + instrument valuation
        using (var val1 = await harness.Client.PostAsJsonAsync("/api/valuations", new
        {
            accountId = fdAccountId,
            asOf = "2026-12-01",
            valueInr = "210000.00",
            costInr = "200000.00",
        }))
        {
            val1.StatusCode.ShouldBe(HttpStatusCode.Created);
            var dto = await val1.Content.ReadFromJsonAsync<ValuationSnapshotDto>();
            dto!.UnrealisedGainInr.ShouldBe("10000.00");
            dto.AgeDays.ShouldBe(10);
            dto.Origin.ShouldBe(ValuationOrigins.Manual);
        }

        // Re-posting same (account, null instrument, asOf) updates in place cleanly without duplicate key error.
        using (var val1Update = await harness.Client.PostAsJsonAsync("/api/valuations", new
        {
            accountId = fdAccountId,
            asOf = "2026-12-01",
            valueInr = "211500.00",
            costInr = "200000.00",
        }))
        {
            val1Update.StatusCode.ShouldBe(HttpStatusCode.Created);
            (await val1Update.Content.ReadFromJsonAsync<ValuationSnapshotDto>())!.ValueInr.ShouldBe("211500.00");
        }

        var valuations = await harness.Client.GetFromJsonAsync<List<ValuationSnapshotDto>>($"/api/valuations?accountId={fdAccountId}");
        valuations!.Count.ShouldBe(1);
        valuations[0].UnrealisedGainInr.ShouldBe("11500.00");

        // Cleanup delete endpoints
        (await harness.Client.DeleteAsync($"/api/fixed-deposits/{fdId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await harness.Client.DeleteAsync($"/api/insurance-policies/{policyId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await harness.Client.DeleteAsync($"/api/loans/{loanId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.AuditLog.AnyAsync(a => a.Action == "fixed_deposit.create")).ShouldBeTrue();
            (await db.AuditLog.AnyAsync(a => a.Action == "insurance_policy.create")).ShouldBeTrue();
            (await db.AuditLog.AnyAsync(a => a.Action == "loan.create")).ShouldBeTrue();
            (await db.AuditLog.AnyAsync(a => a.Action == "valuation.manual_upsert")).ShouldBeTrue();
        }

        LogScan.AssertClean(harness.LogSink, ["HDFC Ergo", "Family Floater", "Apartment", "SBI FD Pool"]);
    }
}
