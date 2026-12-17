using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Rentals;

public sealed class Lease
{
    private Lease() { }

    internal Lease(RentalUnit unit, Tenant tenant, DateOnly startDate, DateOnly? endDate,
        long monthlyRentCents, long depositCents)
    {
        if (unit.LandlordId != tenant.LandlordId)
        {
            throw new DomainValidationException("The unit and tenant must belong to the same landlord.");
        }

        if (startDate == default || endDate < startDate)
        {
            throw new DomainValidationException("The lease dates are invalid.");
        }

        if (monthlyRentCents <= 0 || depositCents < 0)
        {
            throw new DomainValidationException("Rent must be positive and the deposit cannot be negative.");
        }

        Id = Guid.NewGuid();
        LandlordId = unit.LandlordId;
        UnitId = unit.Id;
        TenantId = tenant.Id;
        StartDate = startDate;
        EndDate = endDate;
        MonthlyRentCents = monthlyRentCents;
        DepositCents = depositCents;
    }

    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid TenantId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public long MonthlyRentCents { get; private set; }
    public long DepositCents { get; private set; }

    public bool IsActiveOn(DateOnly day) => day >= StartDate && (EndDate is null || day <= EndDate.Value);

    internal bool Overlaps(DateOnly startDate, DateOnly? endDate) =>
        StartDate <= (endDate ?? DateOnly.MaxValue) && startDate <= (EndDate ?? DateOnly.MaxValue);
}
