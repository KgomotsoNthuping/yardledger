using Xunit;
using YardLedger.Domain.Electricity;
using YardLedger.Domain.Exceptions;

namespace YardLedger.UnitTests.Electricity;

public sealed class ElectricityPricerTests
{
    [Fact]
    public void Split_across_July_uses_each_month_own_block_allowance_and_rate()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var price = ElectricityPricer.Price(new(owner, unit, new(2026, 6, 21), 1000000),
            new(owner, unit, new(2026, 7, 21), 1180000),
            [new(owner, new(2026, 1, 1), 50000, 200, 300),
             new(owner, new(2026, 7, 1), 50000, 250, 350)],
            new Dictionary<DateOnly, long>());
        Assert.Equal(180000, price.UsageWh);
        Assert.Equal(50000, price.AmountCents);
        Assert.Equal(180000, price.Days.Sum(x => x.UsageWh));
        Assert.Equal(100000, price.Days.Sum(x => x.FirstBlockWh));
        Assert.Equal(13000, PriceMonth(price, 6));
        Assert.Equal(37000, PriceMonth(price, 7));
    }

    [Fact]
    public void Residual_Wh_are_conserved_and_previous_monthly_usage_consumes_allowance()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var price = ElectricityPricer.Price(new(owner, unit, new(2026, 7, 10), 0),
            new(owner, unit, new(2026, 7, 13), 1001),
            [new(owner, new(2026, 7, 1), 500, 200, 300)],
            new Dictionary<DateOnly, long> { [new(2026, 7, 1)] = 400 });
        Assert.Equal([334L, 334L, 333L], price.Days.Select(x => x.UsageWh));
        Assert.Equal(100, price.Days.Sum(x => x.FirstBlockWh));
        Assert.Equal(901, price.Days.Sum(x => x.SecondBlockWh));
        Assert.Equal(290, price.AmountCents);
    }

    [Fact]
    public void Missing_tariff_duplicate_date_and_invalid_readings_are_rejected()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var earlier = new MeterReading(owner, unit, new(2026, 6, 1), 1000);
        var later = new MeterReading(owner, unit, new(2026, 6, 2), 2000);
        Assert.Throws<DomainValidationException>(() => ElectricityPricer.Price(earlier, later, [], new Dictionary<DateOnly, long>()));
        Assert.Throws<DomainValidationException>(() => ElectricityPricer.Price(earlier, later,
            [new(owner, new(2026, 1, 1), 500, 200, 300), new(owner, new(2026, 1, 1), 500, 200, 300)],
            new Dictionary<DateOnly, long>()));
        Assert.Throws<DomainValidationException>(() => ElectricityPricer.Price(later, earlier,
            [new(owner, new(2026, 1, 1), 500, 200, 300)], new Dictionary<DateOnly, long>()));
    }

    private static decimal PriceMonth(ElectricityPrice price, int month) =>
        price.Days.Where(x => x.Date.Month == month).Sum(x =>
            (decimal)x.FirstBlockWh * x.FirstBlockCentsPerKwh + (decimal)x.SecondBlockWh * x.SecondBlockCentsPerKwh) / 1000m;
}
