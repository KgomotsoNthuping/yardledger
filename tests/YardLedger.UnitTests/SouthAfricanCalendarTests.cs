using System.Globalization;
using Xunit;
using YardLedger.Domain.Time;

namespace YardLedger.UnitTests;

public sealed class SouthAfricanCalendarTests
{
    [Theory]
    [InlineData("2026-06-30T21:59:59Z", "2026-06-30")]
    [InlineData("2026-06-30T22:00:00Z", "2026-07-01")]
    [InlineData("2026-12-31T22:00:00Z", "2027-01-01")]
    [InlineData("2026-07-01T01:00:00+04:00", "2026-06-30")]
    public void DateAt_uses_the_South_African_calendar_day(string timestamp, string expected)
    {
        var instant = DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture);

        var date = SouthAfricanCalendar.DateAt(instant);

        Assert.Equal(DateOnly.ParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture), date);
    }
}
