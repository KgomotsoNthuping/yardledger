using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;

namespace YardLedger.UnitTests.Ledger;

public sealed class JournalTests
{
    [Fact]
    public void Balanced_journal_preserves_exact_cents_and_scoped_entries()
    {
        var journal = Create([
            new(LedgerAccount.RentalIncome, 0, 250001),
            new(LedgerAccount.TenantReceivable, 250001, 0)]);
        Assert.Equal(250001L, journal.Entries.Sum(x => x.DebitCents));
        Assert.Equal(250001L, journal.Entries.Sum(x => x.CreditCents));
        Assert.All(journal.Entries, entry =>
        {
            Assert.Equal(journal.Id, entry.JournalId);
            Assert.Equal(journal.LandlordId, entry.LandlordId);
        });
        Assert.Equal([1, 2], journal.Entries.Select(x => x.LineNumber));
        Assert.Throws<NotSupportedException>(() => ((IList<JournalEntry>)journal.Entries).Clear());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    public void Lines_require_exactly_one_positive_side(long debit, long credit) =>
        Assert.Throws<DomainValidationException>(() => Create([
            new(LedgerAccount.TenantReceivable, debit, credit), new(LedgerAccount.RentalIncome, 0, 1)]));

    [Fact]
    public void Unbalanced_journal_is_rejected() =>
        Assert.Throws<DomainValidationException>(() => Create([
            new(LedgerAccount.TenantReceivable, 100, 0), new(LedgerAccount.RentalIncome, 0, 99)]));

    [Fact]
    public void Unknown_accounts_and_null_lines_are_rejected()
    {
        Assert.Throws<DomainValidationException>(() => Create([new((LedgerAccount)9999, 1, 0), new(LedgerAccount.Bank, 0, 1)]));
        Assert.Throws<DomainValidationException>(() => Create([null!, new(LedgerAccount.Bank, 0, 1)]));
    }

    [Fact]
    public void Empty_single_and_oversized_journals_are_rejected()
    {
        Assert.Throws<DomainValidationException>(() => Create([]));
        Assert.Throws<DomainValidationException>(() => Create([new(LedgerAccount.Cash, 1, 0)]));
        Assert.Throws<DomainValidationException>(() => Create(Enumerable.Repeat(new JournalLine(LedgerAccount.Bank, 1, 0), 101).ToArray()));
    }

    [Fact]
    public void Overflow_is_rejected_even_when_mathematical_totals_balance() =>
        Assert.Throws<DomainValidationException>(() => Create([
            new(LedgerAccount.TenantReceivable, long.MaxValue, 0), new(LedgerAccount.TenantReceivable, 1, 0),
            new(LedgerAccount.RentalIncome, 0, long.MaxValue), new(LedgerAccount.RentalIncome, 0, 1)]));

    [Fact]
    public void Largest_supported_journal_is_exact()
    {
        var journal = Create([new(LedgerAccount.TenantReceivable, long.MaxValue, 0), new(LedgerAccount.RentalIncome, 0, long.MaxValue)]);
        Assert.Equal(long.MaxValue, journal.Entries.Sum(x => x.DebitCents));
    }

    [Fact]
    public void Replay_compares_the_entire_posting_and_ignores_line_order()
    {
        var first = Create([new(LedgerAccount.TenantReceivable, 250000, 0), new(LedgerAccount.RentalIncome, 0, 250000)]);
        var replay = Journal.CreateManual(first.LandlordId, first.TenantId, first.SourceId, first.PostingDate,
            [new(LedgerAccount.RentalIncome, 0, 250000), new(LedgerAccount.TenantReceivable, 250000, 0)]);
        Assert.NotEqual(first.Id, replay.Id);
        Assert.True(first.HasSamePosting(replay));
        var changed = Journal.CreateManual(first.LandlordId, first.TenantId, first.SourceId, first.PostingDate.AddDays(1),
            [new(LedgerAccount.RentalIncome, 0, 250000), new(LedgerAccount.TenantReceivable, 250000, 0)]);
        Assert.False(first.HasSamePosting(changed));
    }

    [Fact]
    public void Identifiers_and_date_are_required()
    {
        var lines = new JournalLine[] { new(LedgerAccount.Cash, 1, 0), new(LedgerAccount.Bank, 0, 1) };
        var id = Guid.NewGuid();
        Assert.Throws<DomainValidationException>(() => Journal.CreateManual(Guid.Empty, id, id, new(2026, 7, 1), lines));
        Assert.Throws<DomainValidationException>(() => Journal.CreateManual(id, Guid.Empty, id, new(2026, 7, 1), lines));
        Assert.Throws<DomainValidationException>(() => Journal.CreateManual(id, id, Guid.Empty, new(2026, 7, 1), lines));
        Assert.Throws<DomainValidationException>(() => Journal.CreateManual(id, id, id, default, lines));
    }

    private static Journal Create(JournalLine[] lines) => Journal.CreateManual(Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), new DateOnly(2026, 7, 1), lines);
}
