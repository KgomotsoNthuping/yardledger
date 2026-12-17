using Microsoft.EntityFrameworkCore;
using Npgsql;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Billing;

public sealed class RentBillingService(RentalDbContext database, ILandlordContext landlord)
{
    public async Task<int> CatchUpAsync(DateOnly today, CancellationToken cancellationToken)
    {
        if (landlord.LandlordId == Guid.Empty) throw new InvalidOperationException("Billing requires a trusted landlord scope.");
        var leases = await database.Leases.AsNoTracking().Where(x => x.StartDate <= today)
            .OrderBy(x => x.StartDate).ThenBy(x => x.Id).ToArrayAsync(cancellationToken);
        var created = 0;
        foreach (var lease in leases)
        {
            var month = new DateOnly(lease.StartDate.Year, lease.StartDate.Month, 1);
            while (month <= today && month <= lease.EndDate.GetValueOrDefault(DateOnly.MaxValue))
            {
                if (lease.IsActiveOn(month) && await PostAsync(lease, month, cancellationToken)) created++;
                if (month.Year == 9999 && month.Month == 12) break;
                month = month.AddMonths(1);
            }
        }
        return created;
    }

    private async Task<bool> PostAsync(YardLedger.Domain.Rentals.Lease lease, DateOnly month, CancellationToken cancellationToken)
    {
        if (await database.RentCharges.AnyAsync(x => x.LeaseId == lease.Id && x.Month == month, cancellationToken)) return false;
        var chargeId = Guid.NewGuid();
        var journal = Journal.CreateRent(landlord.LandlordId, lease.TenantId, chargeId, month, lease.MonthlyRentCents);
        var charge = new RentCharge(chargeId, lease, month, journal.Id);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        database.Journals.Add(journal);
        database.RentCharges.Add(charge);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return true;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
            postgres.ConstraintName == "IX_rent_charges_landlord_id_lease_id_month")
        {
            await transaction.DisposeAsync();
            database.ChangeTracker.Clear();
            return false;
        }
    }
}
