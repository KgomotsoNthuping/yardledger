using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Ledger;

public sealed class Journal
{
    public const int MaximumLines = 100;
    public const string ManualSource = "manual";
    public const string ReversalSource = "reversal";
    public const string RentSource = "rent";
    public const string ElectricitySource = "electricity";
    public const string PaymentSource = "payment";
    private readonly List<JournalEntry> _entries = [];

    private Journal() { }

    public static Journal CreateManual(Guid landlordId, Guid tenantId, Guid sourceId, DateOnly postingDate,
        IReadOnlyCollection<JournalLine> lines)
    {
        if (landlordId == Guid.Empty || tenantId == Guid.Empty || sourceId == Guid.Empty || postingDate == default)
            throw new DomainValidationException("Posting identifiers and date are required.");
        if (lines is null || lines.Count is < 2 or > MaximumLines)
            throw new DomainValidationException("A journal requires between two and one hundred lines.");

        long debits = 0, credits = 0;
        try
        {
            foreach (var line in lines)
            {
                if (line is null || !Enum.IsDefined(line.Account) ||
                    !((line.DebitCents > 0 && line.CreditCents == 0) || (line.CreditCents > 0 && line.DebitCents == 0)))
                    throw new DomainValidationException("Each line requires a known account and exactly one positive side.");
                debits = checked(debits + line.DebitCents);
                credits = checked(credits + line.CreditCents);
            }
        }
        catch (OverflowException)
        {
            throw new DomainValidationException("Journal totals exceed the supported range.");
        }
        if (debits != credits)
            throw new DomainValidationException("Journal debits and credits must balance.");

        var journal = new Journal
        {
            Id = Guid.NewGuid(), LandlordId = landlordId, TenantId = tenantId, SourceType = ManualSource,
            SourceId = sourceId, PostingDate = postingDate
        };
        foreach (var line in lines.OrderBy(x => x.Account).ThenBy(x => x.DebitCents).ThenBy(x => x.CreditCents))
            journal._entries.Add(new JournalEntry(landlordId, journal.Id, journal._entries.Count + 1, line));
        return journal;
    }

    public Guid Id { get; private set; }
    public Guid? ReversesJournalId { get; private set; }
    public Guid LandlordId { get; private set; }
    public Guid TenantId { get; private set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    public DateOnly PostingDate { get; private set; }
    public IReadOnlyList<JournalEntry> Entries => _entries.AsReadOnly();

    public static Journal Reverse(Journal original, DateOnly postingDate)
    {
        if (original.SourceType != ManualSource || postingDate == default || postingDate < original.PostingDate)
            throw new DomainValidationException("Only a manual journal can be reversed on or after its posting date.");
        var lines = original.Entries.Select(x => new JournalLine(x.Account, x.CreditCents, x.DebitCents)).ToArray();
        var reversal = CreateManual(original.LandlordId, original.TenantId, original.Id, postingDate, lines);
        reversal.SourceType = ReversalSource;
        reversal.ReversesJournalId = original.Id;
        return reversal;
    }

    public static Journal CreateRent(Guid landlordId, Guid tenantId, Guid sourceId, DateOnly month, long amountCents)
    {
        var journal = CreateManual(landlordId, tenantId, sourceId, month,
            [new JournalLine(LedgerAccount.TenantReceivable, amountCents, 0),
             new JournalLine(LedgerAccount.RentalIncome, 0, amountCents)]);
        journal.SourceType = RentSource;
        return journal;
    }

    public static Journal CreateElectricity(Guid landlordId, Guid tenantId, Guid sourceId, DateOnly postingDate, long amountCents)
    {
        var journal = CreateManual(landlordId, tenantId, sourceId, postingDate,
            [new JournalLine(LedgerAccount.TenantReceivable, amountCents, 0),
             new JournalLine(LedgerAccount.ElectricityIncome, 0, amountCents)]);
        journal.SourceType = ElectricitySource;
        return journal;
    }

    public static Journal CreatePayment(Guid landlordId, Guid tenantId, Guid paymentId, DateOnly date,
        long amountCents, bool eft)
    {
        var journal = CreateManual(landlordId, tenantId, paymentId, date,
            [new JournalLine(eft ? LedgerAccount.Bank : LedgerAccount.Cash, amountCents, 0),
             new JournalLine(LedgerAccount.TenantReceivable, 0, amountCents)]);
        journal.SourceType = PaymentSource;
        return journal;
    }

    public Journal Snapshot()
    {
        var copy = new Journal
        {
            Id = Id, LandlordId = LandlordId, TenantId = TenantId, SourceType = SourceType,
            SourceId = SourceId, PostingDate = PostingDate, ReversesJournalId = ReversesJournalId
        };
        copy._entries.AddRange(_entries.Select(x => new JournalEntry(LandlordId, Id, x.LineNumber,
            new JournalLine(x.Account, x.DebitCents, x.CreditCents))));
        return copy;
    }

    public bool HasSamePosting(Journal other) =>
        LandlordId == other.LandlordId && TenantId == other.TenantId && SourceType == other.SourceType &&
        SourceId == other.SourceId && ReversesJournalId == other.ReversesJournalId && PostingDate == other.PostingDate &&
        Entries.OrderBy(x => x.LineNumber).Select(x => new JournalLine(x.Account, x.DebitCents, x.CreditCents))
            .SequenceEqual(other.Entries.OrderBy(x => x.LineNumber).Select(x => new JournalLine(x.Account, x.DebitCents, x.CreditCents)));
}
