using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Ledger;

public sealed class Journal
{
    public const int MaximumLines = 100;
    public const string ManualSource = "manual";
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
    public Guid LandlordId { get; private set; }
    public Guid TenantId { get; private set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    public DateOnly PostingDate { get; private set; }
    public IReadOnlyList<JournalEntry> Entries => _entries.AsReadOnly();

    public bool HasSamePosting(Journal other) =>
        LandlordId == other.LandlordId && TenantId == other.TenantId && SourceType == other.SourceType &&
        SourceId == other.SourceId && PostingDate == other.PostingDate &&
        Entries.OrderBy(x => x.LineNumber).Select(x => new JournalLine(x.Account, x.DebitCents, x.CreditCents))
            .SequenceEqual(other.Entries.OrderBy(x => x.LineNumber).Select(x => new JournalLine(x.Account, x.DebitCents, x.CreditCents)));
}
