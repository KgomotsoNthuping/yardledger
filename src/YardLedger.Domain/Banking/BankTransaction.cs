using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Payments;

namespace YardLedger.Domain.Banking;

public enum BankTransactionStatus { Pending = 1, Posted = 2, Dismissed = 3 }

public sealed class BankTransaction
{
    private BankTransaction() { }
    public BankTransaction(Guid landlordId, Guid accountId, string transactionId, DateOnly postedDate,
        long amountCents, string reference, bool hasBankId, Payment? payment)
    {
        if (landlordId == Guid.Empty || accountId == Guid.Empty ||
            string.IsNullOrWhiteSpace(transactionId) || transactionId.Length > 160 ||
            postedDate == default || amountCents <= 0 || reference.Length > 256)
            throw new DomainValidationException("The bank transaction is invalid.");
        Id = Guid.NewGuid(); LandlordId = landlordId; AccountId = accountId;
        TransactionId = transactionId; PostedDate = postedDate; AmountCents = amountCents;
        Reference = reference; HasBankId = hasBankId;
        Status = payment is null ? BankTransactionStatus.Pending : BankTransactionStatus.Posted;
        TenantId = payment?.TenantId; PaymentId = payment?.Id;
    }
    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid AccountId { get; private set; }
    public string TransactionId { get; private set; } = string.Empty;
    public DateOnly PostedDate { get; private set; }
    public long AmountCents { get; private set; }
    public string Reference { get; private set; } = string.Empty;
    public bool HasBankId { get; private set; }
    public BankTransactionStatus Status { get; private set; }
    public Guid? TenantId { get; private set; }
    public Guid? PaymentId { get; private set; }

    public bool Matches(DateOnly date, long amountCents, string reference, bool hasBankId) =>
        PostedDate == date && AmountCents == amountCents && Reference == reference && HasBankId == hasBankId;

    public void Resolve(Payment payment)
    {
        if (Status != BankTransactionStatus.Pending || payment.LandlordId != LandlordId ||
            payment.Method != PaymentMethod.Eft || payment.Date != PostedDate || payment.AmountCents != AmountCents)
            throw new DomainValidationException("The pending bank transaction cannot be resolved with this payment.");
        TenantId = payment.TenantId; PaymentId = payment.Id; Status = BankTransactionStatus.Posted;
    }

    public void Dismiss()
    {
        if (Status != BankTransactionStatus.Pending)
            throw new DomainValidationException("Only a pending bank transaction can be dismissed.");
        Status = BankTransactionStatus.Dismissed;
    }
}
