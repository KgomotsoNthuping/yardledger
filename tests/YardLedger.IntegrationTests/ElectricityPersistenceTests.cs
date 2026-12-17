using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Electricity;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class ElectricityPersistenceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task July_reading_posts_once_with_conserved_usage_and_scoped_ledger()
    {
        var owner = Guid.NewGuid(); var unit = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        foreach (var tariff in new[] { new { effectiveFrom = "2026-01-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 },
                                       new { effectiveFrom = "2026-07-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 250, secondBlockCentsPerKwh = 350 } })
        {
            using var created = await client.PostAsJsonAsync("/api/v1/tariffs", tariff);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        using var baseLine = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-21", cumulativeWh = 1000000 });
        Assert.Equal(HttpStatusCode.Created, baseLine.StatusCode);
        Assert.Null((await baseLine.Content.ReadFromJsonAsync<ReadingResponse>())!.ChargeId);
        using var priced = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-21", cumulativeWh = 1180000 });
        Assert.Equal(HttpStatusCode.Created, priced.StatusCode);
        var result = (await priced.Content.ReadFromJsonAsync<ReadingResponse>())!;
        Assert.Equal(180000, result.UsageWh);
        Assert.Equal(50000, result.AmountCents);
        Assert.Equal($"/api/v1/units/{unit}/readings/{result.Id}", priced.Headers.Location!.AbsolutePath);
        Assert.Equal(result, await client.GetFromJsonAsync<ReadingResponse>(priced.Headers.Location));
        using var replay = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-21", cumulativeWh = 1180000 });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(result, await replay.Content.ReadFromJsonAsync<ReadingResponse>());
        await using var db = postgres.CreateDatabase(owner);
        var charge = Assert.Single(await db.ElectricityCharges.ToArrayAsync());
        Assert.Equal(result.ChargeId, charge.Id);
        Assert.Equal(180000, await db.MeterUsageDays.SumAsync(x => x.UsageWh));
        Assert.Equal(50000, await db.JournalEntries.Where(x => x.Account == LedgerAccount.TenantReceivable && x.JournalId == charge.JournalId).SumAsync(x => x.DebitCents));
        Assert.Equal(50000, await db.JournalEntries.Where(x => x.Account == LedgerAccount.ElectricityIncome && x.JournalId == charge.JournalId).SumAsync(x => x.CreditCents));
        Assert.DoesNotContain("Synthetic", string.Join('\n', app.Logs.Entries));
    }

    [Fact]
    public async Task Two_readings_in_July_share_the_block_across_a_midmonth_rate_change()
    {
        var owner = Guid.NewGuid(); var unit = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        foreach (var tariff in new[] { new { effectiveFrom = "2026-07-01", blockThresholdWh = 1000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 },
                                       new { effectiveFrom = "2026-07-16", blockThresholdWh = 1000, firstBlockCentsPerKwh = 250, secondBlockCentsPerKwh = 350 } })
        {
            using var created = await client.PostAsJsonAsync("/api/v1/tariffs", tariff);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        using var baseline = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-01", cumulativeWh = 1000 });
        Assert.Equal(HttpStatusCode.Created, baseline.StatusCode);
        using var first = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-11", cumulativeWh = 1700 });
        using var second = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-07-21", cumulativeWh = 2400 });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var firstResult = (await first.Content.ReadFromJsonAsync<ReadingResponse>())!;
        var secondResult = (await second.Content.ReadFromJsonAsync<ReadingResponse>())!;

        // July 1–10: 700 Wh in the first block at 200 = 140 cents.
        // July 11–15: 350 Wh. Only 300 Wh of the monthly first block remain:
        // 300 × 200 / 1,000 + 50 × 300 / 1,000 = 75 cents.
        // July 16–20: 350 Wh in the second block at 350 = 122.5 cents.
        // Second interval rounds 197.5 to 198 cents; both charges total 338.
        Assert.Equal(700, firstResult.UsageWh);
        Assert.Equal(140, firstResult.AmountCents);
        Assert.Equal(700, secondResult.UsageWh);
        Assert.Equal(198, secondResult.AmountCents);
        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(1400, await db.MeterUsageDays.Where(x => x.UnitId == unit).SumAsync(x => x.UsageWh));
        Assert.Equal(20, await db.MeterUsageDays.CountAsync(x => x.UnitId == unit));
        Assert.Equal(338, await db.ElectricityCharges.Where(x => x.UnitId == unit).SumAsync(x => x.AmountCents));
        var journalIds = await db.ElectricityCharges.Where(x => x.UnitId == unit).Select(x => x.JournalId).ToArrayAsync();
        Assert.Equal(338, await db.JournalEntries.Where(x => journalIds.Contains(x.JournalId) && x.Account == LedgerAccount.TenantReceivable)
            .SumAsync(x => x.DebitCents));
    }

    [Fact]
    public async Task Foreign_owner_and_invalid_sequence_cannot_create_or_read_charges()
    {
        var owner = Guid.NewGuid(); var unit = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, owner);
        using var second = Client(app, Guid.NewGuid());
        using var denied = await second.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-21", cumulativeWh = 1000 });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var tariff = await first.PostAsJsonAsync("/api/v1/tariffs", new { effectiveFrom = "2026-01-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 });
        Assert.Equal(HttpStatusCode.Created, tariff.StatusCode);
        using var baseline = await first.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-21", cumulativeWh = 1000 });
        var id = (await baseline.Content.ReadFromJsonAsync<ReadingResponse>())!.Id;
        using var hidden = await second.GetAsync($"/api/v1/units/{unit}/readings/{id}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var reversed = await first.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-20", cumulativeWh = 999 });
        Assert.Equal(HttpStatusCode.Conflict, reversed.StatusCode);
        using var decreased = await first.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-22", cumulativeWh = 999 });
        Assert.Equal(HttpStatusCode.Conflict, decreased.StatusCode);
    }

    [Fact]
    public async Task Concurrent_identical_readings_create_one_charge_and_reject_retroactive_tariff()
    {
        var owner = Guid.NewGuid(); var unit = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        using var tariff = await client.PostAsJsonAsync("/api/v1/tariffs", new
        { effectiveFrom = "2026-01-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 });
        Assert.Equal(HttpStatusCode.Created, tariff.StatusCode);
        using var baseline = await client.PostAsJsonAsync($"/api/v1/units/{unit}/readings", new { date = "2026-06-21", cumulativeWh = 1000000 });
        Assert.Equal(HttpStatusCode.Created, baseline.StatusCode);
        var route = $"/api/v1/units/{unit}/readings";
        var results = await Task.WhenAll(client.PostAsJsonAsync(route, new { date = "2026-07-21", cumulativeWh = 1180000 }),
            client.PostAsJsonAsync(route, new { date = "2026-07-21", cumulativeWh = 1180000 }));
        try
        {
            Assert.Single(results, x => x.StatusCode == HttpStatusCode.Created);
            Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        }
        finally { foreach (var result in results) result.Dispose(); }
        using var backdate = await client.PostAsJsonAsync("/api/v1/tariffs", new
        { effectiveFrom = "2026-07-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 250, secondBlockCentsPerKwh = 350 });
        Assert.Equal(HttpStatusCode.Conflict, backdate.StatusCode);
        await using var db = postgres.CreateDatabase(owner);
        Assert.Single(await db.ElectricityCharges.ToArrayAsync());
        Assert.Equal(30, await db.MeterUsageDays.CountAsync());
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using (var directTariff = new NpgsqlCommand("INSERT INTO tariffs(id,landlord_id,effective_from,block_threshold_wh,first_block_cents_per_kwh,second_block_cents_per_kwh) VALUES(@id,@owner,DATE '2026-07-01',50000,250,350)", connection))
        {
            directTariff.Parameters.AddWithValue("id", Guid.NewGuid()); directTariff.Parameters.AddWithValue("owner", owner);
            var error = await Assert.ThrowsAsync<PostgresException>(() => directTariff.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal("ck_tariffs_retroactive", error.ConstraintName);
        }
        await using (var directReading = new NpgsqlCommand("INSERT INTO meter_readings(id,landlord_id,unit_id,reading_date,cumulative_wh) VALUES(@id,@owner,@unit,DATE '2026-07-22',1181000)", connection))
        {
            directReading.Parameters.AddWithValue("id", Guid.NewGuid()); directReading.Parameters.AddWithValue("owner", owner);
            directReading.Parameters.AddWithValue("unit", unit);
            var error = await Assert.ThrowsAsync<PostgresException>(() => directReading.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal("ck_meter_reading_sequence", error.ConstraintName);
        }
    }

    private async Task<Guid> Seed(Guid owner)
    {
        await using var db = postgres.CreateDatabase(owner);
        var property = new RentalProperty(owner, "Yard", "Synthetic address");
        var unit = property.AddUnit("1");
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "YL-" + Guid.NewGuid().ToString("N"));
        unit.AddLease(tenant, new(2026, 6, 1), new(2026, 8, 31), 250000, 0);
        db.Add(property); db.Add(tenant); await db.SaveChangesAsync();
        return unit.Id;
    }
    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner)); return client;
    }
}
