using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using YardLedger.Application.Exceptions;
using YardLedger.Application.Payments;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Payments;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Payments;

public sealed class PaymentStore(RentalDbContext database, ILandlordContext landlord) : IPaymentStore
{
    public async Task<PaymentResult> PostAsync(Guid tenantId, Guid paymentId, DateOnly date,
        long amountCents, PaymentMethod method, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var result = await PostWithinTransactionAsync(transaction, tenantId, paymentId, date, amountCents, method,
            cancellationToken);
        if (result.Created) await transaction.CommitAsync(cancellationToken);
        return result;
    }

    internal async Task<PaymentResult> PostWithinTransactionAsync(IDbContextTransaction transaction, Guid tenantId,
        Guid paymentId, DateOnly date, long amountCents, PaymentMethod method, CancellationToken cancellationToken)
    {
        var journal = Journal.CreatePayment(landlord.LandlordId, tenantId, paymentId, date,
            amountCents, method == PaymentMethod.Eft);
        var payment = new Payment(landlord.LandlordId, tenantId, paymentId, date, amountCents, method, journal.Id);
        await LockTenant(transaction, tenantId, cancellationToken);
        var existing = await database.Payments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == paymentId, cancellationToken);
        if (existing is not null)
        {
            if (existing.TenantId != tenantId || existing.Date != date || existing.AmountCents != amountCents || existing.Method != method)
                throw new ResourceConflictException();
            return await LoadAsync(existing, false, cancellationToken);
        }
        if (!await database.Tenants.AnyAsync(x => x.Id == tenantId, cancellationToken))
            throw new ResourceNotFoundException();

        var rent = await database.RentCharges.AsNoTracking().Where(x => x.TenantId == tenantId)
            .Select(x => new { x.Id, x.Month, x.AmountCents }).ToArrayAsync(cancellationToken);
        var electricity = await (from charge in database.ElectricityCharges.AsNoTracking()
            join reading in database.MeterReadings.AsNoTracking() on charge.CurrentReadingId equals reading.Id
            where charge.TenantId == tenantId
            select new { charge.Id, Date = reading.Date, charge.AmountCents }).ToArrayAsync(cancellationToken);
        var alreadyAllocated = await database.PaymentAllocations.AsNoTracking().Where(x => x.TenantId == tenantId)
            .Select(x => new { x.RentChargeId, x.ElectricityChargeId, x.AmountCents }).ToArrayAsync(cancellationToken);
        var rentAllocated = alreadyAllocated.Where(x => x.RentChargeId.HasValue)
            .GroupBy(x => x.RentChargeId!.Value).ToDictionary(x => x.Key, x => x.Sum(v => (decimal)v.AmountCents));
        var electricityAllocated = alreadyAllocated.Where(x => x.ElectricityChargeId.HasValue)
            .GroupBy(x => x.ElectricityChargeId!.Value).ToDictionary(x => x.Key, x => x.Sum(v => (decimal)v.AmountCents));
        var charges = rent.Select(x => (x.Id, Date: x.Month, x.AmountCents, IsRent: true,
            Applied: rentAllocated.GetValueOrDefault(x.Id)))
            .Concat(electricity.Select(x => (x.Id, x.Date, x.AmountCents, IsRent: false,
                Applied: electricityAllocated.GetValueOrDefault(x.Id))))
            .OrderBy(x => x.Date).ThenBy(x => x.Id).ToArray();
        var allocations = new List<PaymentAllocation>();
        long remaining = amountCents;
        foreach (var charge in charges)
        {
            if (charge.Date > date) continue;
            var open = (decimal)charge.AmountCents - charge.Applied;
            if (open <= 0 || remaining == 0) continue;
            var applied = (long)Math.Min(remaining, open);
            allocations.Add(new PaymentAllocation(payment, charge.IsRent ? charge.Id : null,
                charge.IsRent ? null : charge.Id, applied));
            remaining = checked(remaining - applied);
        }
        database.Journals.Add(journal);
        database.Payments.Add(payment);
        database.PaymentAllocations.AddRange(allocations);
        await database.SaveChangesAsync(cancellationToken);
        return new(payment, allocations.Select(x => new AllocationResult(x.RentChargeId, x.ElectricityChargeId, x.AmountCents)).ToArray(), remaining, true);
    }

    public async Task<PaymentResult> GetAsync(Guid tenantId, Guid paymentId, CancellationToken cancellationToken)
    {
        var payment = await database.Payments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == paymentId, cancellationToken)
            ?? throw new ResourceNotFoundException();
        return await LoadAsync(payment, false, cancellationToken);
    }

    private async Task<PaymentResult> LoadAsync(Payment payment, bool created, CancellationToken cancellationToken)
    {
        var allocations = await database.PaymentAllocations.AsNoTracking()
            .Where(x => x.PaymentId == payment.Id).OrderBy(x => x.Id)
            .Select(x => new AllocationResult(x.RentChargeId, x.ElectricityChargeId, x.AmountCents))
            .ToArrayAsync(cancellationToken);
        var allocated = allocations.Sum(x => (decimal)x.AmountCents);
        return new(payment, allocations, checked((long)(payment.AmountCents - allocated)), created);
    }

    private async Task LockTenant(IDbContextTransaction transaction, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@tenant, 0))";
        var parameter = command.CreateParameter(); parameter.ParameterName = "tenant";
        parameter.Value = landlord.LandlordId.ToString("N") + tenantId.ToString("N");
        command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
