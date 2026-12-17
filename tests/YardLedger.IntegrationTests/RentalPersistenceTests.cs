using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class RentalPersistenceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Rental_records_survive_a_new_application_instance()
    {
        var owner = Guid.NewGuid();
        await using var first = Application();
        using var client = Client(first, owner);
        var setup = await CreateRental(client);

        await using var second = Application();
        using var reconnected = Client(second, owner);
        Assert.Equal(setup.Property, await reconnected.GetFromJsonAsync<PropertyResponse>($"/api/v1/properties/{setup.Property.Id}"));
        Assert.Equal(setup.Unit, await reconnected.GetFromJsonAsync<UnitResponse>($"/api/v1/units/{setup.Unit.Id}"));
        Assert.Equal(setup.Tenant, await reconnected.GetFromJsonAsync<TenantResponse>($"/api/v1/tenants/{setup.Tenant.Id}"));
        Assert.Equal(setup.Lease, await reconnected.GetFromJsonAsync<LeaseResponse>($"/api/v1/leases/{setup.Lease.Id}"));
        Assert.Single((await reconnected.GetFromJsonAsync<PropertyResponse[]>("/api/v1/properties"))!);
        Assert.Single((await reconnected.GetFromJsonAsync<UnitResponse[]>($"/api/v1/properties/{setup.Property.Id}/units"))!);
        Assert.Single((await reconnected.GetFromJsonAsync<TenantResponse[]>("/api/v1/tenants"))!);
        Assert.Single((await reconnected.GetFromJsonAsync<LeaseResponse[]>("/api/v1/leases"))!);
    }

    [Fact]
    public async Task Another_landlord_cannot_read_or_link_private_records()
    {
        await using var application = Application();
        using var owner = Client(application, Guid.NewGuid());
        using var stranger = Client(application, Guid.NewGuid());
        var setup = await CreateRental(owner);
        foreach (var path in new[]
        {
            $"/api/v1/properties/{setup.Property.Id}", $"/api/v1/properties/{setup.Property.Id}/units",
            $"/api/v1/units/{setup.Unit.Id}", $"/api/v1/tenants/{setup.Tenant.Id}", $"/api/v1/leases/{setup.Lease.Id}"
        })
        {
            using var response = await stranger.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.Empty((await stranger.GetFromJsonAsync<PropertyResponse[]>("/api/v1/properties"))!);
        Assert.Empty((await stranger.GetFromJsonAsync<TenantResponse[]>("/api/v1/tenants"))!);
        Assert.Empty((await stranger.GetFromJsonAsync<LeaseResponse[]>("/api/v1/leases"))!);
        using var unit = await stranger.PostAsJsonAsync($"/api/v1/properties/{setup.Property.Id}/units", new { number = "2" });
        Assert.Equal(HttpStatusCode.NotFound, unit.StatusCode);
        using var crossOwner = await stranger.PostAsJsonAsync("/api/v1/leases", new
        {
            unitId = setup.Unit.Id, tenantId = setup.Tenant.Id, startDate = "2027-01-01", monthlyRentCents = 250000, depositCents = 0
        });
        Assert.Equal(HttpStatusCode.NotFound, crossOwner.StatusCode);
    }

    [Fact]
    public async Task A_request_body_cannot_select_a_different_landlord()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        await using var application = Application();
        using var client = Client(application, owner);
        var property = await Created<PropertyResponse>(client, "/api/v1/properties", new
        {
            name = "Yard", address = "Synthetic address", landlordId = other
        });
        await using var ownScope = postgres.CreateDatabase(owner);
        await using var otherScope = postgres.CreateDatabase(other);
        Assert.True(await ownScope.Properties.AnyAsync(x => x.Id == property.Id));
        Assert.False(await otherScope.Properties.AnyAsync(x => x.Id == property.Id));
    }

    [Fact]
    public async Task Duplicate_units_and_payment_references_return_safe_conflicts()
    {
        await using var application = Application();
        using var client = Client(application, Guid.NewGuid());
        var setup = await CreateRental(client);
        using var duplicate = await client.PostAsJsonAsync($"/api/v1/properties/{setup.Property.Id}/units", new { number = " room 1 " });
        using var reference = await client.PostAsJsonAsync("/api/v1/tenants", new { firstName = "Synthetic", lastName = "PrivateMarker", paymentReference = "yl-001" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reference.StatusCode);
        Assert.DoesNotContain("PrivateMarker", await reference.Content.ReadAsStringAsync());
        Assert.DoesNotContain("PrivateMarker", string.Join('\n', application.Logs.Entries));
        Assert.Single((await client.GetFromJsonAsync<TenantResponse[]>("/api/v1/tenants"))!);
    }

    [Fact]
    public async Task Parallel_lease_requests_allow_one_winner_and_one_conflict()
    {
        await using var application = Application();
        using var client = Client(application, Guid.NewGuid());
        var property = await Created<PropertyResponse>(client, "/api/v1/properties", new { name = "Yard", address = "Synthetic address" });
        var unit = await Created<UnitResponse>(client, $"/api/v1/properties/{property.Id}/units", new { number = "1" });
        var tenant = await Created<TenantResponse>(client, "/api/v1/tenants", new { firstName = "A", lastName = "B", paymentReference = "YL-001" });
        var request = new { unitId = unit.Id, tenantId = tenant.Id, startDate = "2026-07-01", endDate = "2026-07-31", monthlyRentCents = 250000, depositCents = 0 };

        var results = await Task.WhenAll(client.PostAsJsonAsync("/api/v1/leases", request), client.PostAsJsonAsync("/api/v1/leases", request));
        try
        {
            Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
            Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
            Assert.Single((await client.GetFromJsonAsync<LeaseResponse[]>("/api/v1/leases"))!);
        }
        finally { foreach (var result in results) result.Dispose(); }
    }

    [Fact]
    public async Task PostgreSQL_exclusion_constraint_rejects_parallel_stale_contexts()
    {
        var owner = Guid.NewGuid();
        Guid unitId, tenantId;
        await using (var seed = postgres.CreateDatabase(owner))
        {
            var property = new RentalProperty(owner, "Yard", "Synthetic address");
            var unit = property.AddUnit("1");
            var tenant = new Tenant(owner, "A", "B", "YL-001");
            seed.Add(property); seed.Add(tenant);
            await seed.SaveChangesAsync();
            unitId = unit.Id; tenantId = tenant.Id;
        }
        await using var first = postgres.CreateDatabase(owner);
        await using var second = postgres.CreateDatabase(owner);
        var unitA = await first.Units.Include(x => x.Leases).SingleAsync(x => x.Id == unitId);
        var unitB = await second.Units.Include(x => x.Leases).SingleAsync(x => x.Id == unitId);
        var tenantA = await first.Tenants.SingleAsync(x => x.Id == tenantId);
        var tenantB = await second.Tenants.SingleAsync(x => x.Id == tenantId);
        first.Leases.Add(unitA.AddLease(tenantA, new(2026, 7, 1), null, 250000, 0));
        second.Leases.Add(unitB.AddLease(tenantB, new(2026, 7, 31), new(2026, 8, 31), 250000, 0));
        var results = await Task.WhenAll(Save(first), Save(second));
        Assert.Single(results, result => result == "saved");
        Assert.Single(results, result => result == PostgresErrorCodes.ExclusionViolation);
    }

    [Fact]
    public async Task Database_checks_reject_invalid_amounts_and_cross_owner_foreign_keys()
    {
        await using var application = Application();
        using var first = Client(application, Guid.NewGuid());
        using var second = Client(application, Guid.NewGuid());
        var a = await CreateRental(first);
        var b = await CreateRental(second);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var negative = new NpgsqlCommand("UPDATE leases SET monthly_rent_cents = -1 WHERE id = @id", connection);
        negative.Parameters.AddWithValue("id", a.Lease.Id);
        var check = await Assert.ThrowsAsync<PostgresException>(() => negative.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, check.SqlState);
        await using var crossing = new NpgsqlCommand("UPDATE leases SET tenant_id = @tenant WHERE id = @id", connection);
        crossing.Parameters.AddWithValue("id", a.Lease.Id);
        crossing.Parameters.AddWithValue("tenant", b.Tenant.Id);
        var foreign = await Assert.ThrowsAsync<PostgresException>(() => crossing.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, foreign.SqlState);
        await using var dates = new NpgsqlCommand("UPDATE leases SET end_date = start_date - 1 WHERE id = @id", connection);
        dates.Parameters.AddWithValue("id", a.Lease.Id);
        var dateError = await Assert.ThrowsAsync<PostgresException>(() => dates.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, dateError.SqlState);
        await using var unit = new NpgsqlCommand("INSERT INTO units (id, landlord_id, property_id, number) SELECT @id, landlord_id, id, ' room 1 ' FROM properties WHERE id = @property", connection);
        unit.Parameters.AddWithValue("id", Guid.NewGuid());
        unit.Parameters.AddWithValue("property", a.Property.Id);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => unit.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
    }

    [Fact]
    public async Task Migrations_are_repeatable_and_the_model_has_no_pending_changes()
    {
        await using var database = postgres.CreateDatabase(Guid.NewGuid());
        await database.Database.MigrateAsync();
        await database.Database.MigrateAsync();
        Assert.False(database.Database.HasPendingModelChanges());
        Assert.Equal(4, (await database.Database.GetAppliedMigrationsAsync()).Count());
    }

    private ErrorApplication Application() => new(includeProbes: false, connectionString: postgres.ConnectionString);
    private static HttpClient Client(ErrorApplication application, Guid owner)
    {
        var client = application.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }

    private static async Task<string> Save(RentalDbContext database)
    {
        try { await database.SaveChangesAsync(); return "saved"; }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres) { return postgres.SqlState; }
    }

    private static async Task<T> Created<T>(HttpClient client, string path, object request)
    {
        using var result = await client.PostAsJsonAsync(path, request);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        Assert.NotNull(result.Headers.Location);
        return (await result.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<(PropertyResponse Property, UnitResponse Unit, TenantResponse Tenant, LeaseResponse Lease)> CreateRental(HttpClient client)
    {
        var property = await Created<PropertyResponse>(client, "/api/v1/properties", new { name = "Yard", address = "Synthetic address" });
        var unit = await Created<UnitResponse>(client, $"/api/v1/properties/{property.Id}/units", new { number = "Room 1" });
        var tenant = await Created<TenantResponse>(client, "/api/v1/tenants", new { firstName = "Synthetic", lastName = "Tenant", paymentReference = "YL-001" });
        var lease = await Created<LeaseResponse>(client, "/api/v1/leases", new
        {
            unitId = unit.Id, tenantId = tenant.Id, startDate = "2026-07-01", endDate = "2026-07-31", monthlyRentCents = 250000, depositCents = 0
        });
        return (property, unit, tenant, lease);
    }
}
