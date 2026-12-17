using Xunit;
using YardLedger.Domain.Electricity;

namespace YardLedger.UnitTests.Electricity;

public sealed class TariffHandCalculationTests
{
    [Fact]
    public void June_to_July_reading_prices_each_month_with_its_own_allowance()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var result = ElectricityPricer.Price(new(owner, unit, new(2026, 6, 21), 1000000),
            new(owner, unit, new(2026, 7, 21), 1180000),
            [new(owner, new(2026, 1, 1), 50000, 200, 300),
             new(owner, new(2026, 7, 1), 50000, 250, 350)],
            new Dictionary<DateOnly, long>());

        // 180,000 Wh / 30 days = 6,000 Wh/day: 10 days in June, 20 in July.
        // June: 50,000 Wh × 200 / 1,000 = 10,000 cents;
        //       10,000 Wh × 300 / 1,000 = 3,000 cents.
        // July: 50,000 Wh × 250 / 1,000 = 12,500 cents;
        //       70,000 Wh × 350 / 1,000 = 24,500 cents.
        // Total = 13,000 + 37,000 = 50,000 cents. July starts a new block.
        Assert.Equal(30, result.Days.Count);
        Assert.Equal(180000, result.UsageWh);
        Assert.All(result.Days, day => Assert.Equal(6000, day.UsageWh));
        Assert.Equal(50000, result.Days.Where(x => x.Date.Month == 6).Sum(x => x.FirstBlockWh));
        Assert.Equal(10000, result.Days.Where(x => x.Date.Month == 6).Sum(x => x.SecondBlockWh));
        Assert.Equal(50000, result.Days.Where(x => x.Date.Month == 7).Sum(x => x.FirstBlockWh));
        Assert.Equal(70000, result.Days.Where(x => x.Date.Month == 7).Sum(x => x.SecondBlockWh));
        Assert.Equal(50000, result.AmountCents);
    }

    [Fact]
    public void Uneven_days_conserve_Wh_across_month_and_tariff_boundary_then_round_once()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var result = ElectricityPricer.Price(new(owner, unit, new(2026, 6, 29), 0),
            new(owner, unit, new(2026, 7, 2), 1001),
            [new(owner, new(2026, 1, 1), 500, 200, 300),
             new(owner, new(2026, 7, 1), 500, 250, 350)],
            new Dictionary<DateOnly, long>());

        // 1,001 Wh / 3 days = 333 Wh/day plus 1 Wh on the earliest day.
        // June 29–30: 334 + 334 = 668 Wh, with 500 Wh in block one.
        // June: (500 × 200 + 168 × 300) / 1,000 = 150.4 cents.
        // July 1: 333 Wh in the new month's block at 250 = 83.25 cents.
        // Round the combined 233.65 cents once, half away from zero: 234.
        Assert.Equal([new DateOnly(2026, 6, 29), new DateOnly(2026, 6, 30), new DateOnly(2026, 7, 1)],
            result.Days.Select(x => x.Date));
        Assert.Equal([334L, 334L, 333L], result.Days.Select(x => x.UsageWh));
        Assert.Equal([334L, 166L, 333L], result.Days.Select(x => x.FirstBlockWh));
        Assert.Equal([0L, 168L, 0L], result.Days.Select(x => x.SecondBlockWh));
        Assert.Equal(1001, result.Days.Sum(x => x.UsageWh));
        Assert.Equal(234, result.AmountCents);
    }

    [Fact]
    public void Exact_half_cent_rounds_away_from_zero()
    {
        var owner = Guid.NewGuid(); var unit = Guid.NewGuid();
        var result = ElectricityPricer.Price(new(owner, unit, new(2026, 7, 1), 0),
            new(owner, unit, new(2026, 7, 2), 5),
            [new(owner, new(2026, 7, 1), 100, 100, 200)],
            new Dictionary<DateOnly, long>());

        // 5 Wh × 100 cents/kWh / 1,000 = exactly 0.5 cent -> 1 cent.
        Assert.Equal(1, result.AmountCents);
    }
}
