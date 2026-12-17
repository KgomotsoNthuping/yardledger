using YardLedger.Domain.Ledger;

namespace YardLedger.Api.Contracts.Ledger;

public sealed record JournalEntryResponse(int LineNumber, LedgerAccount Account, long DebitCents, long CreditCents);
public sealed record JournalResponse(Guid Id, Guid TenantId, string SourceType, Guid SourceId, Guid? ReversesJournalId,
    DateOnly PostingDate, JournalEntryResponse[] Entries);
public sealed record ReceivableBalanceResponse(Guid TenantId, long BalanceCents);
