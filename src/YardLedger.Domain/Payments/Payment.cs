using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Payments;

public enum PaymentMethod { Cash = 1, Eft = 2 }

public sealed class Payment
{
    private Payment() { }
    public Payment(Guid landlordId, Guid tenantId, Guid id, DateOnly date, long amountCents,
        PaymentMethod method, Guid journalId)
    {
        if (landlordId == Guid.Empty || tenantId == Guid.Empty || id == Guid.Empty || journalId == Guid.Empty ||
            date == default || amountCents <= 0 || !Enum.IsDefined(method))
            throw new DomainValidationException("The payment identifiers, date, amount or method are invalid.");
        Id = id; LandlordId = landlordId; TenantId = tenantId; Date = date;
        AmountCents = amountCents; Method = method; JournalId = journalId;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid TenantId { get; private set; }
    public DateOnly Date { get; private set; }
    public long AmountCents { get; private set; }
    public PaymentMethod Method { get; private set; }
    public Guid JournalId { get; private set; }
}

public sealed class PaymentAllocation
{
    private PaymentAllocation() { }
    public PaymentAllocation(Payment payment, Guid? rentChargeId, Guid? electricityChargeId, long amountCents)
    {
        if ((rentChargeId.HasValue == electricityChargeId.HasValue) || amountCents <= 0)
            throw new DomainValidationException("An allocation requires one charge and a positive amount.");
        Id = Guid.NewGuid(); LandlordId = payment.LandlordId; TenantId = payment.TenantId;
        PaymentId = payment.Id; RentChargeId = rentChargeId; ElectricityChargeId = electricityChargeId;
        AmountCents = amountCents;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid? RentChargeId { get; private set; }
    public Guid? ElectricityChargeId { get; private set; }
    public long AmountCents { get; private set; }
}
