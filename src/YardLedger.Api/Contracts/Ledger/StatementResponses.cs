namespace YardLedger.Api.Contracts.Ledger;

public sealed record StatementLineResponse(Guid JournalId, DateOnly Date, string SourceType,
    long DebitCents, long CreditCents, long BalanceCents);

public sealed record TenantStatementResponse(Guid TenantId, DateOnly From, DateOnly To,
    long OpeningBalanceCents, long ClosingBalanceCents, StatementLineResponse[] Lines);
