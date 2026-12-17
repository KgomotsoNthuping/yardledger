using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Electricity;

public sealed class MeterReading
{
    private MeterReading() { }
    public MeterReading(Guid landlordId, Guid unitId, DateOnly date, long cumulativeWh)
    {
        if (landlordId == Guid.Empty || unitId == Guid.Empty || date == default || cumulativeWh < 0)
            throw new DomainValidationException("The meter reading is invalid.");
        Id = Guid.NewGuid(); LandlordId = landlordId; UnitId = unitId; Date = date; CumulativeWh = cumulativeWh;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid UnitId { get; private set; }
    public DateOnly Date { get; private set; }
    public long CumulativeWh { get; private set; }
}
