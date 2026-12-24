using Xunit;

namespace Laneway.Api.Tests;

public class LedgerReplayRuleTests
{
    private static readonly DateTime First = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Second = First.AddDays(3);

    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void A_request_the_database_lost_schedules_the_user_with_the_ledger_date()
    {
        var step = LedgerReplay.StepFor(null, [Requested(First)]);

        Assert.Equal(ReplayStep.Schedule(First + User.DeletionWindow), step);
    }

    [Fact]
    public void A_cancel_the_database_lost_clears_the_request_it_cancelled()
    {
        var step = LedgerReplay.StepFor(First + User.DeletionWindow, [Requested(First), Cancelled(First, at: Second)]);

        Assert.Equal(ReplayStep.Clear, step);
    }

    [Fact]
    public void A_request_after_a_cancel_wins_even_when_the_events_arrive_out_of_order()
    {
        var step = LedgerReplay.StepFor(
            First + User.DeletionWindow,
            [Requested(Second), Cancelled(First, at: First.AddHours(1)), Requested(First)]);

        Assert.Equal(ReplayStep.Schedule(Second + User.DeletionWindow), step);
    }

    [Fact]
    public void A_database_that_already_matches_the_ledger_is_left_alone()
    {
        Assert.Equal(ReplayStep.Keep, LedgerReplay.StepFor(First + User.DeletionWindow, [Requested(First)]));
        Assert.Equal(ReplayStep.Keep, LedgerReplay.StepFor(null, [Requested(First), Cancelled(First, at: Second)]));
    }

    [Fact]
    public void A_cancel_older_than_the_databases_request_leaves_that_request_alone()
    {
        var step = LedgerReplay.StepFor(Second + User.DeletionWindow, [Requested(First), Cancelled(First, at: Second)]);

        Assert.Equal(ReplayStep.Keep, step);
    }

    [Fact]
    public void A_ledger_request_older_than_the_databases_request_leaves_the_newer_date()
    {
        Assert.Equal(ReplayStep.Keep, LedgerReplay.StepFor(Second + User.DeletionWindow, [Requested(First)]));
    }

    private static LedgerEvent Requested(DateTime at) =>
        new(UserId, LedgerEventKind.Requested, at + User.DeletionWindow, at);

    private static LedgerEvent Cancelled(DateTime requestedAt, DateTime at) =>
        new(UserId, LedgerEventKind.Cancelled, requestedAt + User.DeletionWindow, at);
}
