using Xunit;
using YardLedger.Domain.Banking;
using YardLedger.Domain.Exceptions;

namespace YardLedger.UnitTests.Banking;

public sealed class BankReviewDecisionTests
{
    [Fact]
    public void Dismissal_requires_pending_row_reason_and_utc_audit_time()
    {
        var owner = Guid.NewGuid();
        var row = new BankTransaction(owner, Guid.NewGuid(), "TX-1", new(2026, 7, 24), 30000,
            "UNKNOWN", true, null);
        Assert.Throws<DomainValidationException>(() => new BankReviewDecision(row, BankReviewAction.Dismiss,
            null, null, BankDismissReason.NotTenantReceipt, DateTimeOffset.UtcNow));
        row.Dismiss();
        var time = new DateTimeOffset(2026, 7, 24, 12, 0, 0, TimeSpan.Zero);
        var decision = new BankReviewDecision(row, BankReviewAction.Dismiss, null, null,
            BankDismissReason.NotTenantReceipt, time);
        Assert.Equal(owner, decision.LandlordId);
        Assert.Equal(time, decision.DecidedAtUtc);
        Assert.Throws<DomainValidationException>(() => new BankReviewDecision(row, BankReviewAction.Dismiss,
            null, null, null, time));
        Assert.Throws<DomainValidationException>(() => new BankReviewDecision(row, BankReviewAction.Dismiss,
            null, null, BankDismissReason.Other, time.ToOffset(TimeSpan.FromHours(2))));
        Assert.Throws<DomainValidationException>(() => row.Dismiss());
    }
}
