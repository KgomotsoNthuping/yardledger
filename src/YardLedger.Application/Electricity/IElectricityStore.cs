using YardLedger.Domain.Electricity;

namespace YardLedger.Application.Electricity;

public interface IElectricityStore
{
    Task<Tariff> AddTariffAsync(DateOnly effectiveFrom, long thresholdWh, long firstRate, long secondRate, CancellationToken cancellationToken);
    Task<IReadOnlyList<Tariff>> TariffsAsync(CancellationToken cancellationToken);
    Task<ReadingResult> RecordAsync(Guid unitId, DateOnly date, long cumulativeWh, CancellationToken cancellationToken);
    Task<IReadOnlyList<MeterReading>> ReadingsAsync(Guid unitId, CancellationToken cancellationToken);
    Task<ReadingResult> GetReadingAsync(Guid unitId, Guid readingId, CancellationToken cancellationToken);
}

public sealed record ReadingResult(MeterReading Reading, ElectricityCharge? Charge, bool Created);
