using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using YardLedger.Application.Electricity;
using YardLedger.Application.Exceptions;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Electricity;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Electricity;

public sealed class ElectricityStore(RentalDbContext database, ILandlordContext landlord) : IElectricityStore
{
    public async Task<Tariff> AddTariffAsync(DateOnly effectiveFrom, long thresholdWh, long firstRate, long secondRate,
        CancellationToken cancellationToken)
    {
        var tariff = new Tariff(landlord.LandlordId, effectiveFrom, thresholdWh, firstRate, secondRate);
        await using var tx = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockLandlord(tx, cancellationToken);
        if (await database.Tariffs.AnyAsync(x => x.EffectiveFrom == effectiveFrom, cancellationToken) ||
            await database.MeterUsageDays.AnyAsync(x => x.Date >= effectiveFrom, cancellationToken))
            throw new ResourceConflictException();
        database.Tariffs.Add(tariff);
        try { await database.SaveChangesAsync(cancellationToken); await tx.CommitAsync(cancellationToken); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState == PostgresErrorCodes.UniqueViolation) { throw new ResourceConflictException(); }
        return tariff;
    }

    public async Task<IReadOnlyList<Tariff>> TariffsAsync(CancellationToken cancellationToken) =>
        await database.Tariffs.AsNoTracking().OrderBy(x => x.EffectiveFrom).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<MeterReading>> ReadingsAsync(Guid unitId, CancellationToken cancellationToken)
    {
        if (!await database.Units.AnyAsync(x => x.Id == unitId, cancellationToken)) throw new ResourceNotFoundException();
        return await database.MeterReadings.AsNoTracking().Where(x => x.UnitId == unitId)
            .OrderBy(x => x.Date).ToArrayAsync(cancellationToken);
    }

    public async Task<ReadingResult> GetReadingAsync(Guid unitId, Guid readingId, CancellationToken cancellationToken)
    {
        var reading = await database.MeterReadings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == readingId, cancellationToken)
            ?? throw new ResourceNotFoundException();
        var charge = await database.ElectricityCharges.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CurrentReadingId == reading.Id, cancellationToken);
        return new(reading, charge, false);
    }

    public async Task<ReadingResult> RecordAsync(Guid unitId, DateOnly date, long cumulativeWh,
        CancellationToken cancellationToken)
    {
        var reading = new MeterReading(landlord.LandlordId, unitId, date, cumulativeWh);
        await using var tx = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockLandlord(tx, cancellationToken);
        if (!await database.Units.AnyAsync(x => x.Id == unitId, cancellationToken)) throw new ResourceNotFoundException();
        var previous = await database.MeterReadings.AsNoTracking().Where(x => x.UnitId == unitId)
            .OrderByDescending(x => x.Date).FirstOrDefaultAsync(cancellationToken);
        if (previous is not null && date == previous.Date && cumulativeWh == previous.CumulativeWh)
        {
            var existingCharge = await database.ElectricityCharges.AsNoTracking()
                .SingleOrDefaultAsync(x => x.CurrentReadingId == previous.Id, cancellationToken);
            return new(previous, existingCharge, false);
        }
        if (previous is not null && (date <= previous.Date || cumulativeWh <= previous.CumulativeWh))
            throw new ResourceConflictException();

        ElectricityCharge? charge = null;
        Journal? journal = null;
        if (previous is not null)
        {
            var lastDay = date.AddDays(-1);
            var leases = await database.Leases.AsNoTracking().Where(x => x.UnitId == unitId &&
                x.StartDate <= previous.Date && (x.EndDate == null || x.EndDate >= lastDay)).ToArrayAsync(cancellationToken);
            if (leases.Length != 1) throw new ResourceConflictException();
            var tariffs = await database.Tariffs.AsNoTracking().OrderBy(x => x.EffectiveFrom).ToArrayAsync(cancellationToken);
            var prior = await database.MeterUsageDays.AsNoTracking().Where(x => x.UnitId == unitId &&
                x.Date.Year >= previous.Date.Year && x.Date <= lastDay).ToArrayAsync(cancellationToken);
            var monthUsage = prior.GroupBy(x => new DateOnly(x.Date.Year, x.Date.Month, 1))
                .ToDictionary(x => x.Key, x => x.Sum(day => day.UsageWh));
            var price = ElectricityPricer.Price(previous, reading, tariffs, monthUsage);
            journal = Journal.CreateElectricity(landlord.LandlordId, leases[0].TenantId, reading.Id, date, price.AmountCents);
            charge = new ElectricityCharge(landlord.LandlordId, unitId, leases[0].TenantId,
                previous.Id, reading.Id, journal.Id, price.UsageWh, price.AmountCents);
            database.Journals.Add(journal);
            database.ElectricityCharges.Add(charge);
            database.MeterUsageDays.AddRange(price.Days.Select(day => new MeterUsageDay(charge, day.Date, day.UsageWh)));
        }
        database.MeterReadings.Add(reading);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return new(reading, charge, true);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ResourceConflictException();
        }
    }

    private async Task LockLandlord(IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@owner, 0))";
        var parameter = command.CreateParameter(); parameter.ParameterName = "owner";
        parameter.Value = landlord.LandlordId.ToString("N"); command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
