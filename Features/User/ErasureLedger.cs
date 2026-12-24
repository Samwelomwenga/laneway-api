namespace Laneway.Api;

public interface IErasureLedger
{
    Task WriteAsync(Guid eventId, LedgerEvent entry, CancellationToken token);

    Task<IReadOnlyList<LedgerEvent>> ReadAsync(CancellationToken token);

    Task<int> RemoveWrittenBeforeAsync(DateTime cutoff, CancellationToken token);
}
