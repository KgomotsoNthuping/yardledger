namespace YardLedger.Domain.Ledger;

public sealed record JournalLine(LedgerAccount Account, long DebitCents, long CreditCents);
