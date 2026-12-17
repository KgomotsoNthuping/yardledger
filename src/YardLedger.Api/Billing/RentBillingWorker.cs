using Microsoft.EntityFrameworkCore;
using Npgsql;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Time;
using YardLedger.Infrastructure.Billing;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Api.Billing;

public sealed class RentBillingWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<RentBillingWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunOnce(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken)) await RunOnce(stoppingToken);
    }

    internal async Task RunOnce(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var dataSource = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
            var today = SouthAfricanCalendar.DateAt(clock.GetUtcNow());
            var options = new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(dataSource, x => x.SetPostgresVersion(18, 6)).Options;
            await using var discovery = new RentalDbContext(options, new TrustedLandlord(Guid.Empty));
            var owners = await discovery.Leases.IgnoreQueryFilters().AsNoTracking().Select(x => x.LandlordId).Distinct().ToArrayAsync(cancellationToken);
            foreach (var owner in owners)
            {
                var identity = new TrustedLandlord(owner);
                await using var db = new RentalDbContext(options, identity);
                await new RentBillingService(db, identity).CatchUpAsync(today, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception) { logger.LogError("Rent billing cycle failed; next cycle will retry."); }
    }

    private sealed class TrustedLandlord(Guid id) : ILandlordContext
    {
        public Guid LandlordId => id;
    }
}
