using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Banking;

public sealed class BankAccount
{
    private BankAccount() { }
    public BankAccount(Guid landlordId, string label)
    {
        if (landlordId == Guid.Empty || string.IsNullOrWhiteSpace(label) || label.Trim().Length > 80)
            throw new DomainValidationException("A bank feed needs an owner and a short label.");
        Id = Guid.NewGuid(); LandlordId = landlordId; Label = label.Trim();
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public string Label { get; private set; } = string.Empty;
}
