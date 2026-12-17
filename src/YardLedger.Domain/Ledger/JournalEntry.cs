namespace YardLedger.Domain.Ledger;

public sealed class JournalEntry
{
    private JournalEntry() { }

    internal JournalEntry(Guid landlordId, Guid journalId, int lineNumber, JournalLine line)
    {
        LandlordId = landlordId;
        JournalId = journalId;
        LineNumber = lineNumber;
        Account = line.Account;
        DebitCents = line.DebitCents;
        CreditCents = line.CreditCents;
    }

    public Guid LandlordId { get; private set; }
    public Guid JournalId { get; private set; }
    public int LineNumber { get; private set; }
    public LedgerAccount Account { get; private set; }
    public long DebitCents { get; private set; }
    public long CreditCents { get; private set; }
}
