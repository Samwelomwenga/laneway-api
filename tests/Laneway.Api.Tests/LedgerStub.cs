using System.Collections.Concurrent;

namespace Laneway.Api.Tests;

internal sealed class LedgerStub : IErasureLedger
{
    private readonly ConcurrentDictionary<Guid, LedgerEvent> _objects = new();

    private int _failures;

    private int _readFailures;

    public IReadOnlyList<LedgerEvent> Objects => [.. _objects.Values.OrderBy(e => e.At)];

    public void Fail(int times) => Interlocked.Exchange(ref _failures, times);

    public void FailReads(int times) => Interlocked.Exchange(ref _readFailures, times);

    public Task WriteAsync(Guid eventId, LedgerEvent entry, CancellationToken token)
    {
        if (Interlocked.Decrement(ref _failures) >= 0)
        {
            throw new HttpRequestException("Connection refused (supabase.co:443)");
        }

        _objects.TryAdd(eventId, entry);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LedgerEvent>> ReadAsync(CancellationToken token)
    {
        if (Interlocked.Decrement(ref _readFailures) >= 0)
        {
            throw new HttpRequestException("Connection refused (supabase.co:443)");
        }

        return Task.FromResult<IReadOnlyList<LedgerEvent>>([.. _objects.Values]);
    }

    public Task<int> RemoveWrittenBeforeAsync(DateTime cutoff, CancellationToken token)
    {
        var old = _objects.Where(pair => pair.Value.At < cutoff).Select(pair => pair.Key).ToList();
        return Task.FromResult(old.Count(id => _objects.TryRemove(id, out _)));
    }

    public async Task<IReadOnlyList<LedgerEvent>> AwaitAsync(Func<IReadOnlyList<LedgerEvent>, bool> done, string what)
    {
        for (var attempt = 0; attempt < 250; attempt++)
        {
            var objects = Objects;
            if (done(objects))
            {
                return objects;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"The ledger didn't hold {what} within 5 seconds.");
    }
}
