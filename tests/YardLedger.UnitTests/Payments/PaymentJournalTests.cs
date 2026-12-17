using Xunit;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Payments;
using YardLedger.Domain.Exceptions;

namespace YardLedger.UnitTests.Payments;

public sealed class PaymentJournalTests
{
    [Theory]
    [InlineData(false, LedgerAccount.Cash)]
    [InlineData(true, LedgerAccount.Bank)]
    public void Payment_posts_exact_receivable_credit_and_matching_asset_debit(bool eft, LedgerAccount account)
    {
        var journal = Journal.CreatePayment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new(2026, 7, 1), 123, eft);
        Assert.Equal(Journal.PaymentSource, journal.SourceType);
        Assert.Contains(journal.Entries, x => x.Account == account && x.DebitCents == 123 && x.CreditCents == 0);
        Assert.Contains(journal.Entries, x => x.Account == LedgerAccount.TenantReceivable && x.CreditCents == 123 && x.DebitCents == 0);
        Assert.Equal(2, journal.Entries.Count);
    }

    [Fact]
    public void Payment_rejects_invalid_method_and_nonpositive_amount()
    {
        var owner = Guid.NewGuid(); var tenant = Guid.NewGuid(); var id = Guid.NewGuid();
        Assert.Throws<DomainValidationException>(() => new Payment(owner, tenant, id, new(2026, 7, 1), 0, PaymentMethod.Cash, Guid.NewGuid()));
        Assert.Throws<DomainValidationException>(() => new Payment(owner, tenant, id, new(2026, 7, 1), 1, (PaymentMethod)99, Guid.NewGuid()));
    }
}
