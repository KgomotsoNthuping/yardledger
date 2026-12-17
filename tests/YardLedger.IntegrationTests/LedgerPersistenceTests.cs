using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;
using YardLedger.Infrastructure.Ledger;
using YardLedger.Infrastructure.Persistence;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class LedgerPersistenceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Posted_journal_survives_restart_and_receivable_excludes_counter_entries()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        await using var first = Application();
        using var client = Client(first, owner);
        var source = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync("/api/v1/journals", Request(tenant, source, 250001));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var journal = (await created.Content.ReadFromJsonAsync<JournalResponse>())!;
        Assert.Equal($"/api/v1/journals/{journal.Id}", created.Headers.Location!.AbsolutePath);
        Assert.Equal(250001, journal.Entries.Sum(x => x.DebitCents));
        Assert.Equal(250001, journal.Entries.Sum(x => x.CreditCents));
        await using var second = Application();
        using var reconnected = Client(second, owner);
        var retrieved = (await reconnected.GetFromJsonAsync<JournalResponse>($"/api/v1/journals/{journal.Id}"))!;
        Assert.Equal(journal.Id, retrieved.Id);
        Assert.Equal(journal.Entries, retrieved.Entries);
        Assert.Equal(250001L, (await Balance(reconnected, tenant)).BalanceCents);
        using var paid = await reconnected.PostAsJsonAsync("/api/v1/journals", new
        {
            tenantId = tenant, sourceId = Guid.NewGuid(), postingDate = "2026-07-02",
            lines = new[] { new { account = 1010, debitCents = 260001L, creditCents = 0L }, new { account = 1100, debitCents = 0L, creditCents = 260001L } }
        });
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        Assert.Equal(-10000L, (await Balance(reconnected, tenant)).BalanceCents);
    }

    [Fact]
    public async Task Identical_replay_returns_original_and_changed_payload_returns_safe_conflict()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        await using var application = Application();
        using var client = Client(application, owner);
        var source = Guid.NewGuid();
        using var first = await client.PostAsJsonAsync("/api/v1/journals", Request(tenant, source, 987654321));
        var original = (await first.Content.ReadFromJsonAsync<JournalResponse>())!;
        using var replay = await client.PostAsJsonAsync("/api/v1/journals", new
        {
            tenantId = tenant, sourceId = source, postingDate = "2026-07-01",
            lines = new[] { new { account = 4000, debitCents = 0L, creditCents = 987654321L }, new { account = 1100, debitCents = 987654321L, creditCents = 0L } }
        });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(original.Id, (await replay.Content.ReadFromJsonAsync<JournalResponse>())!.Id);
        var secondTenant = await Tenant(owner);
        foreach (var changed in new[]
        {
            Request(tenant, source, 987654322), Request(secondTenant, source, 987654321),
            Request(tenant, source, 987654321, "2026-07-02")
        })
        {
            using var conflict = await client.PostAsJsonAsync("/api/v1/journals", changed);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.DoesNotContain("98765432", await conflict.Content.ReadAsStringAsync());
            Assert.Equal("application/problem+json", conflict.Content.Headers.ContentType!.MediaType);
        }
        await using var database = postgres.CreateDatabase(owner);
        Assert.Single(await database.Journals.ToArrayAsync());
        Assert.Equal(2, await database.JournalEntries.CountAsync());
        Assert.DoesNotContain("98765432", string.Join('\n', application.Logs.Entries));
    }

    [Fact]
    public async Task Independent_stale_posters_create_one_complete_journal()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var source = Guid.NewGuid();
        var barrier = new PostingBarrier();
        var options = new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(postgres.ConnectionString).AddInterceptors(barrier).Options;
        var landlord = new Owner(owner);
        await using var a = new RentalDbContext(options, landlord);
        await using var b = new RentalDbContext(options, landlord);
        var results = await Task.WhenAll(
            new JournalStore(a, landlord).PostManualAsync(tenant, source, new(2026, 7, 1), Lines(250000), default),
            new JournalStore(b, landlord).PostManualAsync(tenant, source, new(2026, 7, 1), Lines(250000), default));
        Assert.Single(results, x => x.Created);
        Assert.Single(results, x => !x.Created);
        Assert.Equal(results[0].Journal.Id, results[1].Journal.Id);
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Single(await verify.Journals.ToArrayAsync());
        Assert.Equal(2, await verify.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Owner_scope_hides_journals_and_rejects_cross_owner_posting()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        await using var application = Application();
        using var client = Client(application, owner);
        var source = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync("/api/v1/journals", Request(tenant, source, 100));
        var id = (await created.Content.ReadFromJsonAsync<JournalResponse>())!.Id;
        var other = Guid.NewGuid();
        using var stranger = Client(application, other);
        foreach (var path in new[] { $"/api/v1/journals/{id}", $"/api/v1/tenants/{tenant}/receivable-balance" })
        {
            using var response = await stranger.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        using var forbidden = await stranger.PostAsJsonAsync("/api/v1/journals", Request(tenant, source, 100));
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        var theirTenant = await Tenant(other);
        using var independent = await stranger.PostAsJsonAsync("/api/v1/journals", Request(theirTenant, source, 100));
        Assert.Equal(HttpStatusCode.Created, independent.StatusCode);
        await using var scoped = postgres.CreateDatabase(other);
        Assert.Single(await scoped.Journals.ToArrayAsync());
        Assert.Equal(2, await scoped.JournalEntries.CountAsync());
    }

    [Theory]
    [InlineData("POST", "/api/v1/journals")]
    [InlineData("GET", "/api/v1/journals/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/tenants/11111111-1111-1111-1111-111111111111/receivable-balance")]
    public async Task Ledger_routes_require_a_token(string method, string path)
    {
        await using var application = Application();
        using var client = application.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Theory]
    [InlineData("UPDATE journals SET posting_date = posting_date + 1 WHERE id = @id")]
    [InlineData("DELETE FROM journals WHERE id = @id")]
    [InlineData("UPDATE journal_entries SET debit_cents = debit_cents + 1 WHERE journal_id = @id AND debit_cents > 0")]
    [InlineData("DELETE FROM journal_entries WHERE journal_id = @id")]
    [InlineData("INSERT INTO journal_entries (journal_id, landlord_id, line_number, account, debit_cents, credit_cents) SELECT id, landlord_id, 3, 1000, 1, 0 FROM journals WHERE id = @id")]
    [InlineData("TRUNCATE journal_entries")]
    [InlineData("TRUNCATE journals, journal_entries, rent_charges, electricity_charges, meter_usage_days, payments, payment_allocations, bank_transactions, bank_review_decisions")]
    public async Task PostgreSQL_rejects_changes_and_late_additions_to_posted_journals(string sql)
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        await using var database = postgres.CreateDatabase(owner);
        var journal = Journal.CreateManual(owner, tenant, Guid.NewGuid(), new(2026, 7, 1), Lines(100));
        database.Add(journal);
        await database.SaveChangesAsync();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", journal.Id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal(2, await database.JournalEntries.CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Incomplete_unbalanced_or_overflowing_journal_rolls_back_at_commit(int scenario)
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var journal = Guid.NewGuid();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await Header(connection, journal, owner, tenant);
            if (scenario > 0) await Line(connection, journal, owner, 1, 1100, 100, 0);
            if (scenario == 2) await Line(connection, journal, owner, 2, 4000, 0, 99);
            if (scenario == 3)
            {
                await Line(connection, journal, owner, 2, 1100, long.MaxValue, 0);
                await Line(connection, journal, owner, 3, 4000, 0, long.MaxValue);
                await Line(connection, journal, owner, 4, 4000, 0, 100);
            }
            var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal("ck_journals_balanced", error.ConstraintName);
        }
        await using var database = postgres.CreateDatabase(owner);
        Assert.Empty(await database.Journals.ToArrayAsync());
        Assert.Empty(await database.JournalEntries.ToArrayAsync());
    }

    [Fact]
    public async Task Failure_after_header_and_first_entry_leaves_no_partial_source_and_retry_succeeds()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var journal = Guid.NewGuid();
        var source = Guid.NewGuid();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await Header(connection, journal, owner, tenant, source);
            await Line(connection, journal, owner, 1, 1100, 100, 0);
            var error = await Assert.ThrowsAsync<PostgresException>(() => Line(connection, journal, owner, 2, 4000, 0, -100));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            await transaction.RollbackAsync();
        }
        await using var database = postgres.CreateDatabase(owner);
        Assert.Empty(await database.Journals.ToArrayAsync());
        Assert.Empty(await database.JournalEntries.ToArrayAsync());
        var posted = await new JournalStore(database, new Owner(owner)).PostManualAsync(tenant, source, new(2026, 7, 1), Lines(100), default);
        Assert.True(posted.Created);
        Assert.Single(await database.Journals.ToArrayAsync());
        Assert.Equal(2, await database.JournalEntries.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Posting_service_rolls_back_after_saved_rows_or_a_deferred_commit_failure(bool commitFailure)
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var source = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(postgres.ConnectionString)
            .AddInterceptors(new PostingFailure(commitFailure)).Options;
        await using (var failing = new RentalDbContext(options, new Owner(owner)))
        {
            var operation = new JournalStore(failing, new Owner(owner));
            if (commitFailure)
                await Assert.ThrowsAsync<DomainValidationException>(() => operation.PostManualAsync(tenant, source, new(2026, 7, 1), Lines(100), default));
            else
                await Assert.ThrowsAsync<DbUpdateException>(() => operation.PostManualAsync(tenant, source, new(2026, 7, 1), Lines(100), default));
        }
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Empty(await verify.Journals.ToArrayAsync());
        Assert.Empty(await verify.JournalEntries.ToArrayAsync());
        var retry = await new JournalStore(verify, new Owner(owner)).PostManualAsync(tenant, source, new(2026, 7, 1), Lines(100), default);
        Assert.True(retry.Created);
        Assert.Single(await verify.Journals.ToArrayAsync());
        Assert.Equal(2, await verify.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Forcing_constraints_immediate_cannot_allow_a_later_unbalanced_entry()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var id = Guid.NewGuid();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Header(connection, id, owner, tenant);
        await Line(connection, id, owner, 1, 1100, 100, 0);
        await Line(connection, id, owner, 2, 4000, 0, 100);
        await using var immediate = new NpgsqlCommand("SET CONSTRAINTS ALL IMMEDIATE", connection);
        await immediate.ExecuteNonQueryAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => Line(connection, id, owner, 3, 1000, 1, 0));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        await transaction.RollbackAsync();
        await using var verify = postgres.CreateDatabase(owner);
        Assert.Empty(await verify.Journals.ToArrayAsync());
    }

    [Fact]
    public async Task Raw_foreign_tenant_and_entry_owner_cannot_cross_landlords()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var tenant = await Tenant(owner);
        var foreign = await Tenant(other);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => Header(connection, Guid.NewGuid(), owner, foreign));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        await using var transaction = await connection.BeginTransactionAsync();
        var id = Guid.NewGuid();
        await Header(connection, id, owner, tenant);
        error = await Assert.ThrowsAsync<PostgresException>(() => Line(connection, id, other, 1, 1100, 100, 0));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Empty_tenant_balance_is_zero_and_empty_posting_identifiers_are_rejected()
    {
        var owner = Guid.NewGuid();
        var tenant = await Tenant(owner);
        await using var application = Application();
        using var client = Client(application, owner);
        Assert.Equal(0, (await Balance(client, tenant)).BalanceCents);
        foreach (var request in new[] { Request(tenant, Guid.Empty, 100), Request(Guid.Empty, Guid.NewGuid(), 100) })
        {
            using var response = await client.PostAsJsonAsync("/api/v1/journals", request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var nullLine = await client.PostAsJsonAsync("/api/v1/journals", new
        {
            tenantId = tenant, sourceId = Guid.NewGuid(), postingDate = "2026-07-01", lines = new object?[] { null, new { account = 4000, creditCents = 100 } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, nullLine.StatusCode);
    }

    private async Task<Guid> Tenant(Guid owner)
    {
        await using var database = postgres.CreateDatabase(owner);
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "YL-" + Guid.NewGuid().ToString("N"));
        database.Add(tenant);
        await database.SaveChangesAsync();
        return tenant.Id;
    }

    private static JournalLine[] Lines(long amount) => [new(LedgerAccount.TenantReceivable, amount, 0), new(LedgerAccount.RentalIncome, 0, amount)];
    private static object Request(Guid tenant, Guid source, long amount, string date = "2026-07-01") => new
    {
        tenantId = tenant, sourceId = source, postingDate = date,
        lines = new[] { new { account = 1100, debitCents = amount, creditCents = 0L }, new { account = 4000, debitCents = 0L, creditCents = amount } }
    };
    private static async Task<ReceivableBalanceResponse> Balance(HttpClient client, Guid tenant) =>
        (await client.GetFromJsonAsync<ReceivableBalanceResponse>($"/api/v1/tenants/{tenant}/receivable-balance"))!;
    private ErrorApplication Application() => new(includeProbes: false, connectionString: postgres.ConnectionString);
    private static HttpClient Client(ErrorApplication application, Guid owner)
    {
        var client = application.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }
    private static async Task Header(NpgsqlConnection connection, Guid id, Guid owner, Guid tenant, Guid? source = null)
    {
        await using var command = new NpgsqlCommand("INSERT INTO journals (id, landlord_id, tenant_id, source_type, source_id, posting_date) VALUES (@id, @owner, @tenant, 'manual', @source, DATE '2026-07-01')", connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("source", source ?? Guid.NewGuid());
        await command.ExecuteNonQueryAsync();
    }
    private static async Task Line(NpgsqlConnection connection, Guid journal, Guid owner, int number, int account, long debit, long credit)
    {
        await using var command = new NpgsqlCommand("INSERT INTO journal_entries (journal_id, landlord_id, line_number, account, debit_cents, credit_cents) VALUES (@id, @owner, @number, @account, @debit, @credit)", connection);
        command.Parameters.AddWithValue("id", journal);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("number", number);
        command.Parameters.AddWithValue("account", account);
        command.Parameters.AddWithValue("debit", debit);
        command.Parameters.AddWithValue("credit", credit);
        await command.ExecuteNonQueryAsync();
    }
    private sealed class Owner(Guid id) : ILandlordContext { public Guid LandlordId => id; }
    private sealed class PostingFailure(bool commitFailure) : SaveChangesInterceptor
    {
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (!commitFailure) throw new DbUpdateException("Synthetic failure after saving rows.");
            var context = eventData.Context!;
            var journal = context.ChangeTracker.Entries<Journal>().Single().Entity;
            await context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO journal_entries (journal_id, landlord_id, line_number, account, debit_cents, credit_cents) VALUES ({journal.Id}, {journal.LandlordId}, 3, 1000, 1, 0)", cancellationToken);
            return result;
        }
    }
    private sealed class PostingBarrier : SaveChangesInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrivals) == 2) _both.TrySetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }
}
