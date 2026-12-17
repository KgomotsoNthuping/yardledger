namespace YardLedger.Domain.Electricity;

public sealed class ElectricityCharge
{
    private ElectricityCharge() { }
    public ElectricityCharge(Guid landlordId, Guid unitId, Guid tenantId, Guid previousReadingId,
        Guid currentReadingId, Guid journalId, long usageWh, long amountCents)
    {
        Id = Guid.NewGuid(); LandlordId = landlordId; UnitId = unitId; TenantId = tenantId;
        PreviousReadingId = previousReadingId; CurrentReadingId = currentReadingId;
        JournalId = journalId; UsageWh = usageWh; AmountCents = amountCents;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid PreviousReadingId { get; private set; }
    public Guid CurrentReadingId { get; private set; }
    public Guid JournalId { get; private set; }
    public long UsageWh { get; private set; }
    public long AmountCents { get; private set; }
}

public sealed class MeterUsageDay
{
    private MeterUsageDay() { }
    public MeterUsageDay(ElectricityCharge charge, DateOnly date, long usageWh)
    {
        LandlordId = charge.LandlordId; UnitId = charge.UnitId; ChargeId = charge.Id;
        Date = date; UsageWh = usageWh;
    }
    public Guid LandlordId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid ChargeId { get; private set; }
    public DateOnly Date { get; private set; }
    public long UsageWh { get; private set; }
}
