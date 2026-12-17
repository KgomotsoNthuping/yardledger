using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Banking;

namespace YardLedger.Api.Contracts.Banking;

public sealed class DecideBankTransactionRequest
{
    [Required] public BankReviewAction Action { get; init; }
    public Guid? TenantId { get; init; }
    public BankDismissReason? Reason { get; init; }
    public bool ConfirmUnidentified { get; init; }
}

public sealed record BankDecisionResponse(BankReviewAction Action, Guid? TenantId, Guid? PaymentId,
    BankDismissReason? Reason, DateTimeOffset DecidedAtUtc);

public sealed record BankReviewResponse(Guid Id, Guid AccountId, string TransactionId, DateOnly PostedDate,
    long AmountCents, string Reference, bool HasBankId, BankTransactionStatus Status,
    Guid? TenantId, Guid? PaymentId, BankDecisionResponse? Decision);

public sealed record BankReviewQueueResponse(BankReviewResponse[] Items, int? NextOffset);
