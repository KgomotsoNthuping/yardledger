using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Banking;

public enum BankReviewAction { Post = 1, Dismiss = 2 }
public enum BankDismissReason { NotTenantReceipt = 1, DuplicateEvidence = 2, Other = 3 }

public sealed class BankReviewDecision
{
    private BankReviewDecision() { }

    public BankReviewDecision(BankTransaction transaction, BankReviewAction action, Guid? tenantId,
        Guid? paymentId, BankDismissReason? reason, DateTimeOffset decidedAtUtc)
    {
        if (transaction.Status != (action == BankReviewAction.Post ? BankTransactionStatus.Posted : BankTransactionStatus.Dismissed) ||
            (action == BankReviewAction.Post && (tenantId is null || tenantId == Guid.Empty ||
                paymentId is null || paymentId == Guid.Empty || reason is not null ||
                transaction.TenantId != tenantId || transaction.PaymentId != paymentId)) ||
            (action == BankReviewAction.Dismiss && (tenantId is not null || paymentId is not null ||
                reason is null || !Enum.IsDefined(reason.Value))) ||
            !Enum.IsDefined(action) || decidedAtUtc == default || decidedAtUtc.Offset != TimeSpan.Zero)
            throw new DomainValidationException("The bank review decision is invalid.");

        LandlordId = transaction.LandlordId; BankTransactionId = transaction.Id;
        Action = action; TenantId = tenantId; PaymentId = paymentId;
        Reason = reason; DecidedAtUtc = decidedAtUtc;
    }

    public Guid LandlordId { get; private set; }
    public Guid BankTransactionId { get; private set; }
    public BankReviewAction Action { get; private set; }
    public Guid? TenantId { get; private set; }
    public Guid? PaymentId { get; private set; }
    public BankDismissReason? Reason { get; private set; }
    public DateTimeOffset DecidedAtUtc { get; private set; }
}
