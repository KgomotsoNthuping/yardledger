using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;

namespace YardLedger.UnitTests.Ledger;

public sealed class TenantStatementTests
{
    [Fact]
    public void Orders_movements_and_preserves_credit_and_zero_net_adjustments()
    {
        var tenant = Guid.NewGuid(); var first = Guid.NewGuid(); var second = Guid.NewGuid();
        var statement = TenantStatement.Build(tenant, new(2026, 7, 1), new(2026, 7, 31), 50000,
        [
            new(second, new(2026, 7, 2), Journal.PaymentSource, 0, 75000),
            new(first, new(2026, 7, 1), Journal.RentSource, 300000, 0),
            new(Guid.NewGuid(), new(2026, 7, 3), Journal.ManualSource, 500, 500)
        ]);
        Assert.Equal(50000, statement.OpeningBalanceCents);
        Assert.Equal(new long[] { 350000, 275000, 275000 }, statement.Lines.Select(x => x.BalanceCents));
        Assert.Equal(275000, statement.ClosingBalanceCents);
        Assert.Equal(new[] { Journal.RentSource, Journal.PaymentSource, Journal.ManualSource },
            statement.Lines.Select(x => x.SourceType));
    }

    [Fact]
    public void Rejects_invalid_ranges_movements_and_out_of_range_running_balances()
    {
        var tenant = Guid.NewGuid(); var date = new DateOnly(2026, 7, 1);
        Assert.Throws<DomainValidationException>(() => TenantStatement.Build(tenant, date.AddDays(1), date, 0, []));
        Assert.Throws<DomainValidationException>(() => TenantStatement.Build(tenant, date, date, 0,
            [new(Guid.NewGuid(), date.AddDays(1), Journal.PaymentSource, 0, 1)]));
        Assert.Throws<DomainConflictException>(() => TenantStatement.Build(tenant, date, date, long.MaxValue,
            [new(Guid.NewGuid(), date, Journal.RentSource, 1, 0)]));
        Assert.Throws<DomainConflictException>(() => TenantStatement.Build(tenant, date, date, long.MinValue,
            [new(Guid.NewGuid(), date, Journal.PaymentSource, 0, 1)]));
    }
}
