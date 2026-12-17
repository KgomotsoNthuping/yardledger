using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.Infrastructure.Persistence;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class ReversalProofTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Reversal_preserves_original_and_cancels_each_account_exactly()
    {
        var owner = Guid.NewGuid();
        var tenant = await SeedTenant(owner);
        await using var app = App();
        using var client = Client(app, owner);
        var original = await Post(client, tenant, Guid.NewGuid(), 350000);
        Assert.Equal(350000, await Balance(client, tenant));
        using var response = await client.PostAsJsonAsync($"/api/v1/journals/{original.Id}/reversal", new { postingDate = "2026-07-02" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reversal = (await response.Content.ReadFromJsonAsync<JournalResponse>())!;
        Assert.Equal(original.Id, reversal.ReversesJournalId);
        Assert.Equal(original.Id, reversal.SourceId);
        Assert.Equal("reversal", reversal.SourceType);
        Assert.Equal($"/api/v1/journals/{reversal.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(0, await Balance(client, tenant));

        await using var database = postgres.CreateDatabase(owner);
        var stored = await database.Journals.AsNoTracking().Include(x => x.Entries).Where(x => x.TenantId == tenant).ToArrayAsync();
        Assert.Equal(2, stored.Length);
        var entries = stored.SelectMany(x => x.Entries).GroupBy(x => x.Account).ToArray();
        Assert.All(entries, account => Assert.Equal(account.Sum(x => (decimal)x.DebitCents), account.Sum(x => (decimal)x.CreditCents)));
        Assert.Equal(350000, (await client.GetFromJsonAsync<JournalResponse>($"/api/v1/journals/{original.Id}"))!.Entries.Sum(x => x.DebitCents));
        Assert.Equal(4, await database.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Parallel_reversal_attempts_result_in_one_journal_and_stable_replay()
    {
        var owner = Guid.NewGuid();
        var tenant = await SeedTenant(owner);
        await using var app = App();
        using var client = Client(app, owner);
        var original = await Post(client, tenant, Guid.NewGuid(), 100);
        var path = $"/api/v1/journals/{original.Id}/reversal";
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.PostAsJsonAsync(path, new { postingDate = "2026-07-02" })));
        try
        {
            Assert.Single(results, x => x.StatusCode == HttpStatusCode.Created);
            Assert.Equal(5, results.Count(x => x.StatusCode == HttpStatusCode.OK));
            var ids = await Task.WhenAll(results.Select(async x => (await x.Content.ReadFromJsonAsync<JournalResponse>())!.Id));
            Assert.Single(ids.Distinct());
        }
        finally { foreach (var result in results) result.Dispose(); }
        using var changed = await client.PostAsJsonAsync(path, new { postingDate = "2026-07-03" });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("application/problem+json", changed.Content.Headers.ContentType!.MediaType);
        Assert.Equal(0, await Balance(client, tenant));
        await using var database = postgres.CreateDatabase(owner);
        Assert.Equal(2, await database.Journals.CountAsync());
        Assert.Equal(4, await database.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Reversal_rejects_another_owner_unknown_journal_second_order_and_early_date()
    {
        var owner = Guid.NewGuid();
        var tenant = await SeedTenant(owner);
        await using var app = App();
        using var client = Client(app, owner);
        using var other = Client(app, Guid.NewGuid());
        var original = await Post(client, tenant, Guid.NewGuid(), 100);
        foreach (var path in new[] { $"/api/v1/journals/{original.Id}/reversal", $"/api/v1/journals/{Guid.NewGuid()}/reversal" })
        {
            using var missing = await other.PostAsJsonAsync(path, new { postingDate = "2026-07-02" });
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        using var early = await client.PostAsJsonAsync($"/api/v1/journals/{original.Id}/reversal", new { postingDate = "2026-06-30" });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        using var reversed = await client.PostAsJsonAsync($"/api/v1/journals/{original.Id}/reversal", new { postingDate = "2026-07-02" });
        var reversal = (await reversed.Content.ReadFromJsonAsync<JournalResponse>())!;
        using var secondOrder = await client.PostAsJsonAsync($"/api/v1/journals/{reversal.Id}/reversal", new { postingDate = "2026-07-03" });
        Assert.Equal(HttpStatusCode.BadRequest, secondOrder.StatusCode);
        using var unauthenticated = await app.CreateClient().PostAsJsonAsync($"/api/v1/journals/{original.Id}/reversal", new { postingDate = "2026-07-02" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
    }

    [Fact]
    public async Task Database_rejects_unlinked_mismatched_or_wrong_owner_reversal()
    {
        var owner = Guid.NewGuid();
        var tenant = await SeedTenant(owner);
        var otherOwnTenant = await SeedTenant(owner);
        var other = Guid.NewGuid();
        var otherTenant = await SeedTenant(other);
        await using var app = App();
        using var client = Client(app, owner);
        var original = await Post(client, tenant, Guid.NewGuid(), 100);
        var attempts = new[] { (owner, tenant, 99L), (owner, otherOwnTenant, 100L), (other, otherTenant, 100L) };
        foreach (var attempt in attempts)
        {
            await using var connection = new NpgsqlConnection(postgres.ConnectionString);
            await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync();
            var id = Guid.NewGuid();
            try
            {
                await using (var header = new NpgsqlCommand("INSERT INTO journals (id,landlord_id,tenant_id,source_type,source_id,reverses_journal_id,posting_date) VALUES (@id,@owner,@tenant,'reversal',@original,@original,DATE '2026-07-02')", connection))
                {
                    header.Parameters.AddWithValue("id", id); header.Parameters.AddWithValue("owner", attempt.Item1);
                    header.Parameters.AddWithValue("tenant", attempt.Item2); header.Parameters.AddWithValue("original", original.Id);
                    await header.ExecuteNonQueryAsync();
                }
                foreach (var line in new[] { (1, 4000, attempt.Item3, 0L), (2, 1100, 0L, attempt.Item3) })
                {
                    await using var entry = new NpgsqlCommand("INSERT INTO journal_entries(journal_id,landlord_id,line_number,account,debit_cents,credit_cents) VALUES(@id,@owner,@number,@account,@debit,@credit)", connection);
                    entry.Parameters.AddWithValue("id", id); entry.Parameters.AddWithValue("owner", attempt.Item1);
                    entry.Parameters.AddWithValue("number", line.Item1); entry.Parameters.AddWithValue("account", line.Item2);
                    entry.Parameters.AddWithValue("debit", line.Item3); entry.Parameters.AddWithValue("credit", line.Item4);
                    await entry.ExecuteNonQueryAsync();
                }
                var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
                Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
                Assert.Equal("ck_journals_reversal", error.ConstraintName);
            }
            catch (PostgresException error)
            {
                Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
                await tx.RollbackAsync();
            }
        }
        await using var database = postgres.CreateDatabase(owner);
        Assert.Single(await database.Journals.ToArrayAsync());
    }

    [Fact]
    public async Task Every_seeded_tenant_balance_equals_independent_raw_receivable_sum_with_replay_and_reversal()
    {
        var owner = Guid.NewGuid();
        var tenants = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SeedTenant(owner)));
        await using var app = App();
        using var client = Client(app, owner);
        var originals = new List<JournalResponse>();
        foreach (var tenant in tenants)
        {
            var source = Guid.NewGuid();
            var first = await Post(client, tenant, source, 50000 + Array.IndexOf(tenants, tenant) * 10000);
            originals.Add(first);
            using var replay = await client.PostAsJsonAsync("/api/v1/journals", new { tenantId = tenant, sourceId = source, postingDate = "2026-07-01",
                lines = new[] { new { account = 1100, debitCents = first.Entries.Single(x => x.Account == LedgerAccount.TenantReceivable).DebitCents, creditCents = 0L },
                    new { account = 4000, debitCents = 0L, creditCents = first.Entries.Single(x => x.Account == LedgerAccount.TenantReceivable).DebitCents } } });
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        }
        using var reversal = await client.PostAsJsonAsync($"/api/v1/journals/{originals[0].Id}/reversal", new { postingDate = "2026-07-02" });
        Assert.Equal(HttpStatusCode.Created, reversal.StatusCode);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        foreach (var tenant in tenants)
        {
            await using var command = new NpgsqlCommand("SELECT coalesce(sum(e.debit_cents::numeric-e.credit_cents::numeric),0) FROM journal_entries e JOIN journals j ON j.id=e.journal_id WHERE j.landlord_id=@owner AND j.tenant_id=@tenant AND e.account=1100", connection);
            command.Parameters.AddWithValue("owner", owner); command.Parameters.AddWithValue("tenant", tenant);
            var raw = Convert.ToInt64(await command.ExecuteScalarAsync());
            Assert.Equal(raw, await Balance(client, tenant));
        }
        await using (var complete = new NpgsqlCommand("SELECT count(*) FROM (SELECT j.id FROM journals j JOIN journal_entries e ON e.journal_id=j.id WHERE j.landlord_id=@owner GROUP BY j.id HAVING count(*) < 2 OR sum(e.debit_cents::numeric) <> sum(e.credit_cents::numeric)) invalid", connection))
        {
            complete.Parameters.AddWithValue("owner", owner);
            Assert.Equal(0L, await complete.ExecuteScalarAsync());
        }
        Assert.Equal(0, await Balance(client, tenants[0]));
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Equal(5, await verify.Journals.CountAsync());
    }

    private async Task<Guid> SeedTenant(Guid owner)
    {
        await using var db = postgres.CreateDatabase(owner);
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "YL-" + Guid.NewGuid().ToString("N"));
        db.Add(tenant); await db.SaveChangesAsync(); return tenant.Id;
    }
    private ErrorApplication App() => new(includeProbes: false, connectionString: postgres.ConnectionString);
    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner)); return client;
    }
    private static async Task<JournalResponse> Post(HttpClient client, Guid tenant, Guid source, long cents)
    {
        using var result = await client.PostAsJsonAsync("/api/v1/journals", new { tenantId = tenant, sourceId = source, postingDate = "2026-07-01",
            lines = new[] { new { account = 1100, debitCents = cents, creditCents = 0L }, new { account = 4000, debitCents = 0L, creditCents = cents } } });
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        return (await result.Content.ReadFromJsonAsync<JournalResponse>())!;
    }
    private static async Task<long> Balance(HttpClient client, Guid tenant) =>
        (await client.GetFromJsonAsync<ReceivableBalanceResponse>($"/api/v1/tenants/{tenant}/receivable-balance"))!.BalanceCents;
}
