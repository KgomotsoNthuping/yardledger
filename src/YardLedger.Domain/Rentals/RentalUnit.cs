using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Rentals;

public sealed class RentalUnit
{
    public const int NumberMaxLength = 50;
    private readonly List<Lease> _leases = [];

    private RentalUnit() { }

    internal RentalUnit(RentalProperty property, string number)
    {
        Number = RentalGuard.RequiredText(number, NumberMaxLength);
        NormalizedNumber = Number.ToUpperInvariant();
        Id = Guid.NewGuid();
        PropertyId = property.Id;
        LandlordId = property.LandlordId;
    }

    public Guid Id { get; private set; }
    public Guid PropertyId { get; private set; }
    public Guid LandlordId { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public string NormalizedNumber { get; private set; } = string.Empty;
    public IReadOnlyList<Lease> Leases => _leases.AsReadOnly();

    public Lease AddLease(Tenant tenant, DateOnly startDate, DateOnly? endDate,
        long monthlyRentCents, long depositCents)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var lease = new Lease(this, tenant, startDate, endDate, monthlyRentCents, depositCents);
        if (_leases.Any(existing => existing.Overlaps(lease.StartDate, lease.EndDate)))
        {
            throw new DomainConflictException("The unit already has a lease during that period.");
        }

        _leases.Add(lease);
        return lease;
    }
}
