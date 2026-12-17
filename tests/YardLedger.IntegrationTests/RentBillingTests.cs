using Microsoft.EntityFrameworkCore;
using Xunit;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Rentals;
using YardLedger.Domain.Ledger;
using YardLedger.Infrastructure.Billing;
using YardLedger.Infrastructure.Persistence;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class RentBillingTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Catch_up_bills_only_first_day_eligible_leases_once_and_preserves_exact_cents()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 6, 1), new(2026, 8, 15), 250001);
        await Seed(owner, new(2026, 7, 2), null, 200000);
        await Seed(owner, new(2026, 8, 1), null, 180000);
        await Seed(owner, new(2026, 9, 1), null, 70000);
        var scope = new Owner(owner);
        await using (var db = postgres.CreateDatabase(owner))
        {
            var billing = new RentBillingService(db, scope);
            Assert.Equal(5, await billing.CatchUpAsync(new(2026, 8, 31), default));
            Assert.Equal(0, await billing.CatchUpAsync(new(2026, 8, 31), default));
            var charges = await db.RentCharges.OrderBy(x => x.Month).ThenBy(x => x.AmountCents).ToArrayAsync();
            Assert.Equal([new DateOnly(2026, 6, 1), new(2026, 7, 1), new(2026, 8, 1)], charges.Select(x => x.Month).Distinct());
            Assert.Equal(3, charges.Count(x => x.AmountCents == 250001));
            Assert.Equal(1, charges.Count(x => x.AmountCents == 200000));
            Assert.Equal(1, charges.Count(x => x.AmountCents == 180000));
            Assert.Equal(1130003L, charges.Sum(x => x.AmountCents));
        }
        await using var newProcess = postgres.CreateDatabase(owner);
        Assert.Equal(5, await newProcess.Journals.CountAsync(x => x.SourceType == Journal.RentSource));
        Assert.Equal(10, await newProcess.JournalEntries.CountAsync());
        Assert.Equal(0, await new RentBillingService(newProcess, scope).CatchUpAsync(new(2026, 8, 31), default));
        Assert.Equal(3, await new RentBillingService(newProcess, scope).CatchUpAsync(new(2026, 9, 30), default));
    }

    [Fact]
    public async Task Two_independent_replicas_bill_one_lease_once()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null, 250000);
        await using var a = postgres.CreateDatabase(owner);
        await using var b = postgres.CreateDatabase(owner);
        var results = await Task.WhenAll(new RentBillingService(a, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default),
            new RentBillingService(b, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        Assert.Equal(1, results.Sum());
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Single(await verify.RentCharges.ToArrayAsync());
        Assert.Single(await verify.Journals.ToArrayAsync());
        Assert.Equal(2, await verify.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task July_reference_case_bills_three_leases_once_across_replicas_and_ignores_vacancy()
    {
        var owner = Guid.NewGuid();
        var month = new DateOnly(2026, 7, 1);
        var end = new DateOnly(2026, 7, 31);
        var rents = new long[] { 250000, 200000, 180000 };
        var leases = new Dictionary<Guid, (Guid TenantId, long Rent)>();
        await using (var seed = postgres.CreateDatabase(owner))
        {
            var property = new RentalProperty(owner, "Synthetic July yard", "Synthetic address");
            for (var i = 0; i < rents.Length; i++)
            {
                var tenant = new Tenant(owner, "Synthetic", "Tenant", $"YL-{i + 1:D3}");
                var lease = property.AddUnit($"Room {i + 1}").AddLease(tenant, month, end, rents[i], 0);
                leases.Add(lease.Id, (tenant.Id, rents[i]));
                seed.Add(tenant);
            }
            property.AddUnit("Vacant room");
            seed.Add(property);
            await seed.SaveChangesAsync();
        }

        await using (var first = postgres.CreateDatabase(owner))
        await using (var second = postgres.CreateDatabase(owner))
        {
            var counts = await Task.WhenAll(
                new RentBillingService(first, new Owner(owner)).CatchUpAsync(end, default),
                new RentBillingService(second, new Owner(owner)).CatchUpAsync(end, default));
            Assert.Equal(3, counts.Sum());
        }
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Equal(0, await new RentBillingService(verify, new Owner(owner)).CatchUpAsync(end, default));
        Assert.Equal(4, await verify.Units.CountAsync());
        Assert.Equal(3, await verify.Leases.CountAsync());
        var charges = await verify.RentCharges.AsNoTracking().ToArrayAsync();
        Assert.Equal(3, charges.Length);
        Assert.Equal(630000L, charges.Sum(x => x.AmountCents));
        Assert.Equal(leases.Keys.OrderBy(x => x), charges.Select(x => x.LeaseId).OrderBy(x => x));
        var journals = await verify.Journals.AsNoTracking().Include(x => x.Entries).ToArrayAsync();
        Assert.Equal(3, journals.Length);
        Assert.Equal(6, await verify.JournalEntries.CountAsync());
        foreach (var charge in charges)
        {
            var expected = leases[charge.LeaseId];
            Assert.Equal((expected.TenantId, expected.Rent, month), (charge.TenantId, charge.AmountCents, charge.Month));
            var journal = Assert.Single(journals, x => x.Id == charge.JournalId);
            Assert.Equal((charge.Id, charge.TenantId, month, Journal.RentSource),
                (journal.SourceId, journal.TenantId, journal.PostingDate, journal.SourceType));
            Assert.Equal(2, journal.Entries.Count);
            var debit = Assert.Single(journal.Entries, x => x.Account == LedgerAccount.TenantReceivable);
            var credit = Assert.Single(journal.Entries, x => x.Account == LedgerAccount.RentalIncome);
            Assert.Equal((expected.Rent, 0L), (debit.DebitCents, debit.CreditCents));
            Assert.Equal((0L, expected.Rent), (credit.DebitCents, credit.CreditCents));
        }
    }

    [Fact]
    public async Task Empty_scope_cannot_run_billing_or_read_private_charges()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null, 100);
        await using var empty = postgres.CreateDatabase(Guid.Empty);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new RentBillingService(empty, new Owner(Guid.Empty)).CatchUpAsync(new(2026, 7, 31), default));
        await using var real = postgres.CreateDatabase(owner);
        await new RentBillingService(real, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default);
        Assert.Empty(await empty.RentCharges.ToArrayAsync());
        Assert.Empty(await empty.Journals.ToArrayAsync());
    }

    private async Task Seed(Guid owner, DateOnly start, DateOnly? end, long rent)
    {
        await using var db = postgres.CreateDatabase(owner);
        var property = new RentalProperty(owner, "Yard", "Synthetic address");
        var unit = property.AddUnit(Guid.NewGuid().ToString("N"));
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "YL-" + Guid.NewGuid().ToString("N"));
        unit.AddLease(tenant, start, end, rent, 0);
        db.Add(property); db.Add(tenant);
        await db.SaveChangesAsync();
    }
    private sealed class Owner(Guid id) : ILandlordContext { public Guid LandlordId => id; }
}
