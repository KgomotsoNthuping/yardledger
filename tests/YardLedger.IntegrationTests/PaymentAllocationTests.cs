using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Payments;
using YardLedger.Api.Contracts.Electricity;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class PaymentAllocationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Cash_and_eft_settle_oldest_charges_partially_and_leave_surplus_credit()
    {
        var owner = Guid.NewGuid(); var tenant = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var firstId = Guid.NewGuid();
        var route = $"/api/v1/tenants/{tenant}/payments";
        using var first = await client.PostAsJsonAsync(route, new { sourceId = firstId, date = "2026-08-01", amountCents = 150L, method = 1 });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var result = (await first.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Equal(0, result.UnallocatedCents);
        Assert.Equal([100L, 50L], result.Allocations.Select(x => x.AmountCents));
        Assert.All(result.Allocations, x => Assert.NotNull(x.RentChargeId));
        var retrieved = (await client.GetFromJsonAsync<PaymentResponse>(first.Headers.Location))!;
        Assert.Equal(result.Id, retrieved.Id);
        Assert.Equal(result.UnallocatedCents, retrieved.UnallocatedCents);
        Assert.Equal(result.Allocations.OrderBy(x => x.RentChargeId), retrieved.Allocations.OrderBy(x => x.RentChargeId));
        using var replay = await client.PostAsJsonAsync(route, new { sourceId = firstId, date = "2026-08-01", amountCents = 150L, method = 1 });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayed = (await replay.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Equal(result.Allocations.OrderBy(x => x.RentChargeId), replayed.Allocations.OrderBy(x => x.RentChargeId));
        await using (var inspected = postgres.CreateDatabase(owner))
        {
            Assert.Equal(2, await inspected.PaymentAllocations.Where(x => x.TenantId == tenant).CountAsync());
            Assert.Equal(150, await inspected.PaymentAllocations.Where(x => x.TenantId == tenant).SumAsync(x => x.AmountCents));
        }
        using var changed = await client.PostAsJsonAsync(route, new { sourceId = firstId, date = "2026-08-01", amountCents = 151L, method = 1 });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using var second = await client.PostAsJsonAsync(route, new { sourceId = Guid.NewGuid(), date = "2026-08-01", amountCents = 100L, method = 2 });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var eft = (await second.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Single(eft.Allocations);
        Assert.Equal(50, eft.Allocations[0].AmountCents);
        Assert.Equal(50, eft.UnallocatedCents);

        await using (var connection = new NpgsqlConnection(postgres.ConnectionString))
        {
            await connection.OpenAsync();
            await using var excess = new NpgsqlCommand("INSERT INTO payment_allocations(id,landlord_id,tenant_id,payment_id,rent_charge_id,amount_cents) VALUES(@id,@owner,@tenant,@payment,@charge,1)", connection);
            excess.Parameters.AddWithValue("id", Guid.NewGuid()); excess.Parameters.AddWithValue("owner", owner);
            excess.Parameters.AddWithValue("tenant", tenant); excess.Parameters.AddWithValue("payment", eft.Id);
            excess.Parameters.AddWithValue("charge", result.Allocations[0].RentChargeId!.Value);
            var error = await Assert.ThrowsAsync<PostgresException>(() => excess.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal("ck_payment_allocation", error.ConstraintName);
        }

        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(2, await db.Payments.CountAsync());
        Assert.Equal(3, await db.PaymentAllocations.CountAsync());
        Assert.Equal(-50, await (from e in db.JournalEntries join j in db.Journals on e.JournalId equals j.Id
            where j.TenantId == tenant && e.Account == LedgerAccount.TenantReceivable
            select (long?)(e.DebitCents - e.CreditCents)).SumAsync());
        Assert.Equal(150, await db.JournalEntries.Where(x => x.Account == LedgerAccount.Cash && x.DebitCents > 0).SumAsync(x => x.DebitCents));
        Assert.Equal(100, await db.JournalEntries.Where(x => x.Account == LedgerAccount.Bank && x.DebitCents > 0).SumAsync(x => x.DebitCents));
        using var hidden = Client(app, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await hidden.GetAsync(first.Headers.Location)).StatusCode);
        using var denied = await hidden.PostAsJsonAsync(route, new { sourceId = Guid.NewGuid(), date = "2026-08-01", amountCents = 1L, method = 1 });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var anonymous = app.CreateClient();
        using var unauthorized = await anonymous.GetAsync(first.Headers.Location);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Concurrent_payments_do_not_overallocate_one_charge()
    {
        var owner = Guid.NewGuid(); var tenant = await Seed(owner, secondCharge: false);
        await using (var seeded = postgres.CreateDatabase(owner))
            Assert.Single(await seeded.RentCharges.Where(x => x.TenantId == tenant).ToArrayAsync());
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, owner); using var second = Client(app, owner);
        var route = $"/api/v1/tenants/{tenant}/payments";
        var results = await Task.WhenAll(
            first.PostAsJsonAsync(route, new { sourceId = Guid.NewGuid(), date = "2026-08-01", amountCents = 90L, method = 1 }),
            second.PostAsJsonAsync(route, new { sourceId = Guid.NewGuid(), date = "2026-08-01", amountCents = 90L, method = 1 }));
        try
        {
            Assert.All(results, x => Assert.Equal(HttpStatusCode.Created, x.StatusCode));
            var posted = await Task.WhenAll(results.Select(x => x.Content.ReadFromJsonAsync<PaymentResponse>()));
            await using var inspected = postgres.CreateDatabase(owner);
            Assert.Equal(100, await inspected.PaymentAllocations.Where(x => x.TenantId == tenant).SumAsync(x => x.AmountCents));
            Assert.Equal(100, posted.Sum(x => x!.Allocations.Sum(a => a.AmountCents)));
            Assert.Equal(80, posted.Sum(x => x!.UnallocatedCents));
        }
        finally { foreach (var response in results) response.Dispose(); }
        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(100, await db.PaymentAllocations.SumAsync(x => x.AmountCents));
    }

    [Fact]
    public async Task Same_source_guid_is_scoped_to_each_landlord()
    {
        var ownerA = Guid.NewGuid(); var ownerB = Guid.NewGuid();
        var tenantA = await Seed(ownerA, secondCharge: false);
        var tenantB = await Seed(ownerB, secondCharge: false);
        var source = Guid.NewGuid();
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, ownerA); using var second = Client(app, ownerB);
        using var a = await first.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/payments",
            new { sourceId = source, date = "2026-08-01", amountCents = 25L, method = 1 });
        using var b = await second.PostAsJsonAsync($"/api/v1/tenants/{tenantB}/payments",
            new { sourceId = source, date = "2026-08-01", amountCents = 40L, method = 2 });
        Assert.Equal(HttpStatusCode.Created, a.StatusCode);
        Assert.Equal(HttpStatusCode.Created, b.StatusCode);
        await using var scoped = postgres.CreateDatabase(ownerA);
        Assert.Equal(25, (await scoped.Payments.SingleAsync(x => x.Id == source)).AmountCents);
        Assert.Equal(2, await scoped.Payments.IgnoreQueryFilters().CountAsync(x => x.Id == source));
    }

    [Fact]
    public async Task Rent_then_electricity_allocates_in_date_order_and_database_rejects_excess()
    {
        var owner = Guid.NewGuid(); var tenant = await Seed(owner);
        await using var db = postgres.CreateDatabase(owner);
        var unit = await db.Units.Where(x => x.LandlordId == owner).Select(x => x.Id).SingleAsync();
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        using var tariff = await client.PostAsJsonAsync("/api/v1/tariffs", new
        { effectiveFrom = "2026-07-01", blockThresholdWh = 1000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 });
        Assert.Equal(HttpStatusCode.Created, tariff.StatusCode);
        using var baseline = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-01", cumulativeWh = 1000 });
        Assert.Equal(HttpStatusCode.Created, baseline.StatusCode);
        using var reading = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-02", cumulativeWh = 1500 });
        Assert.Equal(HttpStatusCode.Created, reading.StatusCode);
        var chargeId = (await reading.Content.ReadFromJsonAsync<ReadingResponse>())!.ChargeId;
        var paymentId = Guid.NewGuid();
        using var paid = await client.PostAsJsonAsync($"/api/v1/tenants/{tenant}/payments",
            new { sourceId = paymentId, date = "2026-07-03", amountCents = 250L, method = 2 });
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        var result = (await paid.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Equal([100L, 100L, 50L], result.Allocations.Select(x => x.AmountCents));
        Assert.Equal(chargeId, result.Allocations[^1].ElectricityChargeId);
        Assert.Equal(0, result.UnallocatedCents);
        using var nextReading = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-03", cumulativeWh = 2000 });
        Assert.Equal(HttpStatusCode.Created, nextReading.StatusCode);
        var nextChargeId = (await nextReading.Content.ReadFromJsonAsync<ReadingResponse>())!.ChargeId;
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var extra = new NpgsqlCommand("INSERT INTO payment_allocations(id,landlord_id,tenant_id,payment_id,electricity_charge_id,amount_cents) VALUES(@id,@owner,@tenant,@payment,@charge,1)", connection);
        extra.Parameters.AddWithValue("id", Guid.NewGuid()); extra.Parameters.AddWithValue("owner", owner);
        extra.Parameters.AddWithValue("tenant", tenant); extra.Parameters.AddWithValue("payment", paymentId);
        extra.Parameters.AddWithValue("charge", nextChargeId!.Value);
        var error = await Assert.ThrowsAsync<PostgresException>(() => extra.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_payment_allocation", error.ConstraintName);
        Assert.Equal(250, await db.PaymentAllocations.Where(x => x.TenantId == tenant).SumAsync(x => x.AmountCents));
    }

    private async Task<Guid> Seed(Guid owner, bool secondCharge = true)
    {
        await using var db = postgres.CreateDatabase(owner);
        var property = new RentalProperty(owner, "Payment yard", "Synthetic address");
        var unit = property.AddUnit("1");
        var tenant = new Tenant(owner, "Synthetic", "Payer", "YL-" + Guid.NewGuid().ToString("N"));
        var lease = unit.AddLease(tenant, new(2026, 6, 1), secondCharge ? new(2026, 7, 31) : new(2026, 6, 30), 100, 0);
        db.Add(property); db.Add(tenant);
        var months = secondCharge ? new[] { new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 1) } : [new DateOnly(2026, 6, 1)];
        foreach (var month in months)
        {
            var id = Guid.NewGuid(); var journal = Journal.CreateRent(owner, tenant.Id, id, month, 100);
            db.Journals.Add(journal); db.RentCharges.Add(new RentCharge(id, lease, month, journal.Id));
        }
        await db.SaveChangesAsync();
        return tenant.Id;
    }

    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }
}
