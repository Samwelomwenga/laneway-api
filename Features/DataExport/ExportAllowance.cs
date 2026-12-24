namespace Laneway.Api;

public static class ExportAllowance
{
    public const int Starts = 5;

    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    public static TimeSpan? RetryAfter(IEnumerable<DateTime> starts, DateTime now)
    {
        var recent = starts.Where(start => start > now - Window).Order().ToList();
        return recent.Count < Starts ? null : recent[recent.Count - Starts] + Window - now;
    }
}
