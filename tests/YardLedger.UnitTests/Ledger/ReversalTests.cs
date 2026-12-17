using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;

namespace YardLedger.UnitTests.Ledger;

public sealed class ReversalTests
{
    [Fact]
    public void Reversal_mirrors_multiline_journal_and_preserves_the_original()
    {
        var original = Journal.CreateManual(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new(2026, 7, 1),
            [new(LedgerAccount.TenantReceivable, 300, 0), new(LedgerAccount.RentalIncome, 0, 200),
             new(LedgerAccount.ElectricityIncome, 0, 100)]);
        var reversal = Journal.Reverse(original, new(2026, 7, 2));
        Assert.Equal(original.Id, reversal.ReversesJournalId);
        Assert.Equal(original.Id, reversal.SourceId);
        Assert.Equal(Journal.ReversalSource, reversal.SourceType);
        Assert.Equal(original.TenantId, reversal.TenantId);
        Assert.All(original.Entries, entry => Assert.Contains(reversal.Entries, reverse =>
            reverse.Account == entry.Account && reverse.DebitCents == entry.CreditCents && reverse.CreditCents == entry.DebitCents));
        Assert.Equal(Journal.ManualSource, original.SourceType);
        Assert.Null(original.ReversesJournalId);
    }

    [Fact]
    public void Reversal_date_cannot_precede_original_and_a_reversal_cannot_be_reversed()
    {
        var original = Journal.CreateManual(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new(2026, 7, 1),
            [new(LedgerAccount.Bank, 1, 0), new(LedgerAccount.TenantReceivable, 0, 1)]);
        Assert.Throws<DomainValidationException>(() => Journal.Reverse(original, new(2026, 6, 30)));
        Assert.Throws<DomainValidationException>(() => Journal.Reverse(original, default));
        Assert.Throws<DomainValidationException>(() => Journal.Reverse(Journal.Reverse(original, original.PostingDate), new(2026, 7, 2)));
    }
}
