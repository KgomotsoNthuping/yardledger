using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;

namespace YardLedger.Domain.Billing;

public sealed class RentCharge
{
    private RentCharge() { }
    public RentCharge(Guid id, Lease lease, DateOnly month, Guid journalId)
    {
        if (id == Guid.Empty || month.Day != 1 || !lease.IsActiveOn(month) || journalId == Guid.Empty)
            throw new DomainValidationException("The lease must be active on the first day of the billing month.");
        Id = id;
        LandlordId = lease.LandlordId;
        LeaseId = lease.Id;
        TenantId = lease.TenantId;
        Month = month;
        AmountCents = lease.MonthlyRentCents;
        JournalId = journalId;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid LeaseId { get; private set; }
    public Guid TenantId { get; private set; }
    public DateOnly Month { get; private set; }
    public long AmountCents { get; private set; }
    public Guid JournalId { get; private set; }
}
