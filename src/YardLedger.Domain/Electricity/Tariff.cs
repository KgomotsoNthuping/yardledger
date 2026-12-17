using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Electricity;

public sealed class Tariff
{
    private Tariff() { }
    public Tariff(Guid landlordId, DateOnly effectiveFrom, long blockThresholdWh,
        long firstBlockCentsPerKwh, long secondBlockCentsPerKwh)
    {
        if (landlordId == Guid.Empty || effectiveFrom == default || blockThresholdWh <= 0 ||
            firstBlockCentsPerKwh <= 0 || secondBlockCentsPerKwh <= 0)
            throw new DomainValidationException("The tariff requires a date, threshold and positive rates.");
        Id = Guid.NewGuid(); LandlordId = landlordId; EffectiveFrom = effectiveFrom;
        BlockThresholdWh = blockThresholdWh; FirstBlockCentsPerKwh = firstBlockCentsPerKwh;
        SecondBlockCentsPerKwh = secondBlockCentsPerKwh;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public long BlockThresholdWh { get; private set; }
    public long FirstBlockCentsPerKwh { get; private set; }
    public long SecondBlockCentsPerKwh { get; private set; }
}
