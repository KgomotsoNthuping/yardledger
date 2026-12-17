using YardLedger.Domain.Banking;

namespace YardLedger.Application.Banking;

public sealed record BankReviewQueue(IReadOnlyList<BankTransaction> Items, int? NextOffset);
public sealed record BankReviewResult(BankTransaction Transaction, BankReviewDecision? Decision, bool Created);

public interface IBankReviewStore
{
    Task<BankReviewQueue> PendingAsync(Guid accountId, int offset, int limit, CancellationToken token);
    Task<BankReviewResult> GetAsync(Guid accountId, Guid rowId, CancellationToken token);
    Task<BankReviewResult> DecideAsync(Guid accountId, Guid rowId, BankReviewAction action,
        Guid? tenantId, BankDismissReason? reason, bool confirmUnidentified, CancellationToken token);
}
