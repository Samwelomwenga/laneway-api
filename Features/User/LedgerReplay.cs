namespace Laneway.Api;

public enum ReplayAction
{
    Keep,
    Schedule,
    Clear
}

public readonly record struct ReplayStep(ReplayAction Action, DateTime? DeletionDate)
{
    public static ReplayStep Keep { get; } = new(ReplayAction.Keep, null);

    public static ReplayStep Clear { get; } = new(ReplayAction.Clear, null);

    public static ReplayStep Schedule(DateTime deletionDate) => new(ReplayAction.Schedule, deletionDate);
}

public static class LedgerReplay
{
    public static ReplayStep StepFor(DateTime? stored, IEnumerable<LedgerEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var latest = events.OrderBy(e => e.At).ThenBy(e => e.Kind).LastOrDefault();
        return latest switch
        {
            { Kind: LedgerEventKind.Requested } when stored is null || stored < latest.DeletionDate =>
                ReplayStep.Schedule(latest.DeletionDate),
            { Kind: LedgerEventKind.Cancelled } when stored <= latest.DeletionDate => ReplayStep.Clear,
            _ => ReplayStep.Keep
        };
    }
}
