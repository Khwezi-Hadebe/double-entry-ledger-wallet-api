namespace WalletLedger.Core.Services;

/// <summary>Timestamps are stored in UTC, but the business day is South African.</summary>
public static class BusinessCalendar
{
    private static readonly TimeZoneInfo SouthAfrica = TimeZoneInfo.FindSystemTimeZoneById("Africa/Johannesburg");

    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), SouthAfrica).DateTime);
}
