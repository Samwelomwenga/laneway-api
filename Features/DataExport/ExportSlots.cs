namespace Laneway.Api;

public sealed class ExportSlots : IDisposable
{
    public const int Count = 3;

    private readonly SemaphoreSlim _free = new(Count, Count);

    private readonly HashSet<Guid> _running = [];

    public IDisposable? TryHold(Guid userId)
    {
        lock (_running)
        {
            return _running.Add(userId) ? new Released(() => Release(userId)) : null;
        }
    }

    public IDisposable? TryTake() => _free.Wait(0) ? new Released(() => _free.Release()) : null;

    public void Dispose() => _free.Dispose();

    private void Release(Guid userId)
    {
        lock (_running)
        {
            _running.Remove(userId);
        }
    }

    private sealed class Released(Action release) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                release();
            }
        }
    }
}
