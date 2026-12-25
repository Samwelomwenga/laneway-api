namespace Laneway.Api;

public enum LedgerEventKind
{
    Requested,
    Cancelled
}

public sealed record LedgerEvent(Guid UserId, LedgerEventKind Kind, DateTime DeletionDate, DateTime At);
