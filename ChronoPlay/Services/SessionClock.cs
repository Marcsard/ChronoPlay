namespace ChronoPlay.Services;

internal static class SessionClock
{
    public static TimeSpan ElapsedSince(DateTime sessionStart, DateTime now)
    {
        TimeSpan elapsed = now - sessionStart;
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    public static bool ShouldFinish(bool freeTime, TimeSpan elapsed, TimeSpan target) =>
        !freeTime && elapsed >= target;

    public static decimal CalculateCharge(TimeSpan elapsed, decimal hourlyRate) =>
        Math.Round((decimal)elapsed.TotalHours * hourlyRate, 2);
}
