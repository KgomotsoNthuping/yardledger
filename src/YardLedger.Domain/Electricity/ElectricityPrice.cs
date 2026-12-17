using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Electricity;

public sealed record UsageDay(DateOnly Date, long UsageWh, long FirstBlockWh, long SecondBlockWh,
    long FirstBlockCentsPerKwh, long SecondBlockCentsPerKwh);

public sealed record ElectricityPrice(long UsageWh, long AmountCents, IReadOnlyList<UsageDay> Days);

public static class ElectricityPricer
{
    public static ElectricityPrice Price(MeterReading previous, MeterReading current,
        IReadOnlyCollection<Tariff> tariffs, IReadOnlyDictionary<DateOnly, long> billedMonthlyWh)
    {
        if (previous.LandlordId != current.LandlordId || previous.UnitId != current.UnitId ||
            current.Date <= previous.Date || current.CumulativeWh <= previous.CumulativeWh)
            throw new DomainValidationException("Readings must advance in date and cumulative Wh for the same unit.");
        var ordered = tariffs.OrderBy(x => x.EffectiveFrom).ToArray();
        if (ordered.Any(x => x.LandlordId != previous.LandlordId) ||
            ordered.Select(x => x.EffectiveFrom).Distinct().Count() != ordered.Length ||
            billedMonthlyWh.Values.Any(x => x < 0))
            throw new DomainValidationException("Tariff or prior usage data is invalid.");
        var span = current.Date.DayNumber - previous.Date.DayNumber;
        if (span > 366) throw new DomainValidationException("Readings must be at most one year apart.");
        var usage = current.CumulativeWh - previous.CumulativeWh;
        var quotient = usage / span;
        var remainder = usage % span;
        var running = new Dictionary<DateOnly, long>(billedMonthlyWh);
        var days = new List<UsageDay>(span);
        decimal totalMilliCents = 0;
        try
        {
            for (var index = 0; index < span; index++)
            {
                var date = previous.Date.AddDays(index);
                var tariff = ordered.LastOrDefault(x => x.EffectiveFrom <= date)
                    ?? throw new DomainValidationException("A tariff is missing for a consumption day.");
                var month = new DateOnly(date.Year, date.Month, 1);
                var used = running.GetValueOrDefault(month);
                var dayWh = quotient + (index < remainder ? 1 : 0);
                var firstWh = Math.Min(dayWh, Math.Max(0, tariff.BlockThresholdWh - used));
                var secondWh = dayWh - firstWh;
                running[month] = checked(used + dayWh);
                totalMilliCents = checked(totalMilliCents + (decimal)firstWh * tariff.FirstBlockCentsPerKwh +
                    (decimal)secondWh * tariff.SecondBlockCentsPerKwh);
                days.Add(new(date, dayWh, firstWh, secondWh,
                    tariff.FirstBlockCentsPerKwh, tariff.SecondBlockCentsPerKwh));
            }
            var cents = decimal.Round(totalMilliCents / 1000m, 0, MidpointRounding.AwayFromZero);
            if (cents > long.MaxValue || cents <= 0) throw new DomainValidationException("The electricity amount is outside the supported range.");
            return new(usage, (long)cents, days);
        }
        catch (OverflowException)
        {
            throw new DomainValidationException("The electricity amount is outside the supported range.");
        }
    }
}
