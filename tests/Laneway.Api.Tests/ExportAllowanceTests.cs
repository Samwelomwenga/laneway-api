using Xunit;

namespace Laneway.Api.Tests;

public class ExportAllowanceTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Four_starts_in_the_last_day_leave_a_fifth_open()
    {
        Assert.Null(ExportAllowance.RetryAfter(HoursAgo(1, 2, 3, 4), Now));
    }

    [Fact]
    public void Five_starts_wait_until_the_oldest_is_a_day_old()
    {
        Assert.Equal(TimeSpan.FromHours(4), ExportAllowance.RetryAfter(HoursAgo(20, 1, 2, 3, 4), Now));
    }

    [Fact]
    public void A_start_exactly_a_day_ago_has_left_the_window()
    {
        Assert.Null(ExportAllowance.RetryAfter(HoursAgo(24, 1, 2, 3, 4), Now));
    }

    [Fact]
    public void Six_starts_wait_until_two_have_left()
    {
        Assert.Equal(TimeSpan.FromHours(6), ExportAllowance.RetryAfter(HoursAgo(20, 18, 1, 2, 3, 4), Now));
    }

    private static List<DateTime> HoursAgo(params int[] hours) => [.. hours.Select(h => Now.AddHours(-h))];
}
