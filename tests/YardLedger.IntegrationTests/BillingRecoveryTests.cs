using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;
using YardLedger.Api.Billing;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Rentals;
using YardLedger.Infrastructure.Billing;
using YardLedger.Infrastructure.Persistence;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class BillingRecoveryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Stale_parallel_scopes_commit_one_charge_and_one_complete_journal()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null);
        var barrier = new SaveBarrier();
        var options = new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(postgres.ConnectionString)
            .AddInterceptors(barrier).Options;
        await using var a = new RentalDbContext(options, new Owner(owner));
        await using var b = new RentalDbContext(options, new Owner(owner));
        var results = await Task.WhenAll(
            new RentBillingService(a, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default),
            new RentBillingService(b, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        Assert.Equal(1, results.Sum());
        await AssertComplete(owner, 1);
    }

    [Fact]
    public async Task Interrupted_save_rolls_back_every_row_and_a_new_process_catches_up()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null);
        var options = new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(postgres.ConnectionString)
            .AddInterceptors(new CrashAfterSave()).Options;
        await using (var interrupted = new RentalDbContext(options, new Owner(owner)))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                new RentBillingService(interrupted, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        }
        await AssertComplete(owner, 0);
        await using var restarted = postgres.CreateDatabase(owner);
        Assert.Equal(1, await new RentBillingService(restarted, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        await AssertComplete(owner, 1);
    }

    [Fact]
    public async Task Lost_acknowledgement_after_commit_is_safe_on_replay()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null);
        await using (var first = postgres.CreateDatabase(owner))
            Assert.Equal(1, await new RentBillingService(first, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        await using var retry = postgres.CreateDatabase(owner);
        Assert.Equal(0, await new RentBillingService(retry, new Owner(owner)).CatchUpAsync(new(2026, 7, 31), default));
        await AssertComplete(owner, 1);
    }

    [Fact]
    public async Task Worker_uses_South_African_midnight_and_recovers_a_missed_month()
    {
        var owner = Guid.NewGuid();
        await Seed(owner, new(2026, 7, 1), null);
        var clock = new AdjustableClock(new(2026, 6, 30, 21, 59, 59, TimeSpan.Zero));
        var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        await using (dataSource)
        {
            using var services = new ServiceCollection().AddSingleton(dataSource).BuildServiceProvider();
            var worker = new RentBillingWorker(services.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<RentBillingWorker>.Instance);
            await worker.RunOnce(default);
            await AssertComplete(owner, 0);
            clock.Set(new(2026, 6, 30, 22, 0, 0, TimeSpan.Zero));
            await worker.RunOnce(default);
            await AssertComplete(owner, 1);
            clock.Set(new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero));
            await worker.RunOnce(default);
            await worker.RunOnce(default);
            await AssertComplete(owner, 2);
        }
    }

    private async Task Seed(Guid owner, DateOnly start, DateOnly? end)
    {
        await using var db = postgres.CreateDatabase(owner);
        var property = new RentalProperty(owner, "Yard", "Synthetic address");
        var unit = property.AddUnit(Guid.NewGuid().ToString("N"));
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "YL-" + Guid.NewGuid().ToString("N"));
        unit.AddLease(tenant, start, end, 250000, 0);
        db.Add(property); db.Add(tenant); await db.SaveChangesAsync();
    }

    private async Task AssertComplete(Guid owner, int expected)
    {
        await using var db = postgres.CreateDatabase(owner);
        var charges = await db.RentCharges.AsNoTracking().ToArrayAsync();
        Assert.Equal(expected, charges.Length);
        Assert.Equal(expected, await db.Journals.CountAsync());
        Assert.Equal(expected * 2, await db.JournalEntries.CountAsync());
        foreach (var charge in charges)
        {
            var journal = await db.Journals.Include(x => x.Entries).SingleAsync(x => x.Id == charge.JournalId);
            Assert.Equal(charge.Id, journal.SourceId);
            Assert.Equal(charge.Month, journal.PostingDate);
            Assert.Equal(250000L, journal.Entries.Sum(x => x.DebitCents));
            Assert.Equal(250000L, journal.Entries.Sum(x => x.CreditCents));
        }
    }

    private sealed class Owner(Guid id) : ILandlordContext { public Guid LandlordId => id; }
    private sealed class AdjustableClock(DateTimeOffset instant) : TimeProvider
    {
        private DateTimeOffset _instant = instant;
        public override DateTimeOffset GetUtcNow() => _instant;
        public void Set(DateTimeOffset value) => _instant = value;
    }
    private sealed class CrashAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new DbUpdateException("Synthetic interruption before commit."));
    }
    private sealed class SaveBarrier : SaveChangesInterceptor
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
