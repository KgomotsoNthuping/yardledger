using System.ComponentModel.DataAnnotations;

namespace YardLedger.Api.Contracts.Electricity;

public sealed class CreateTariffRequest
{
    [Required] public DateOnly EffectiveFrom { get; init; }
    [Range(1, long.MaxValue)] public long BlockThresholdWh { get; init; }
    [Range(1, long.MaxValue)] public long FirstBlockCentsPerKwh { get; init; }
    [Range(1, long.MaxValue)] public long SecondBlockCentsPerKwh { get; init; }
}

public sealed class CreateReadingRequest
{
    [Required] public DateOnly Date { get; init; }
    [Range(0, long.MaxValue)] public long CumulativeWh { get; init; }
}

public sealed record TariffResponse(Guid Id, DateOnly EffectiveFrom, long BlockThresholdWh,
    long FirstBlockCentsPerKwh, long SecondBlockCentsPerKwh);
public sealed record ReadingResponse(Guid Id, Guid UnitId, DateOnly Date, long CumulativeWh,
    Guid? ChargeId, long? UsageWh, long? AmountCents);
