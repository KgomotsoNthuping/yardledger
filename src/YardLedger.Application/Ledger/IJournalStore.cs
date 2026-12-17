using YardLedger.Domain.Ledger;

namespace YardLedger.Application.Ledger;

public interface IJournalStore
{
    Task<PostingResult> PostManualAsync(Guid tenantId, Guid sourceId, DateOnly postingDate,
        IReadOnlyCollection<JournalLine> lines, CancellationToken cancellationToken);
    Task<PostingResult> ReverseAsync(Guid journalId, DateOnly postingDate, CancellationToken cancellationToken);
    Task<Journal> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<long> ReceivableBalanceAsync(Guid tenantId, CancellationToken cancellationToken);
    Task<TenantStatement> StatementAsync(Guid tenantId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

public sealed record PostingResult(Journal Journal, bool Created);
