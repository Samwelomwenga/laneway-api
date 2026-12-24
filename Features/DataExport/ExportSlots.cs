namespace Laneway.Api;

public sealed class ExportSlots : IDisposable
{
    public const int Count = 3;

    private readonly SemaphoreSlim _free = new(Count, Count);

    public IDisposable? TryTake() => _free.Wait(0) ? new Slot(_free) : null;

    public void Dispose() => _free.Dispose();

    private sealed class Slot(SemaphoreSlim free) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                free.Release();
            }
        }
    }
}
