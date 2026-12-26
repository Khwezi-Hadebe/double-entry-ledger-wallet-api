using WalletLedger.Core.Services;

namespace WalletLedger.UnitTests;

public sealed class BusinessCalendarTests
{
    [Theory]
    [InlineData("2026-03-01T21:59:59Z", "2026-03-01")]
    [InlineData("2026-03-01T22:00:00Z", "2026-03-02")]
    public void Business_day_changes_at_midnight_in_south_africa(string utcNow, string expected)
    {
        var clock = new FixedClock(DateTimeOffset.Parse(utcNow, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), BusinessCalendar.Today(clock));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
