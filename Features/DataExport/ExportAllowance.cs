namespace Laneway.Api;

public static class ExportAllowance
{
    public const int Starts = 5;

    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    public static int StartsLeft(IEnumerable<DateTime> starts, DateTime now) =>
        Math.Max(0, Starts - InWindow(starts, now).Count);

    public static TimeSpan? RetryAfter(IEnumerable<DateTime> starts, DateTime now)
    {
        var recent = InWindow(starts, now);
        return recent.Count < Starts ? null : recent[recent.Count - Starts] + Window - now;
    }

    private static List<DateTime> InWindow(IEnumerable<DateTime> starts, DateTime now) =>
        starts.Where(start => start > now - Window).Order().ToList();
}
