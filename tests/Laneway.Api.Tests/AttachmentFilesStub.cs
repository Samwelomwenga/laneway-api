using System.Collections.Concurrent;

namespace Laneway.Api.Tests;

internal sealed class AttachmentFilesStub : IAttachmentFiles
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

    public void Put(string key, byte[] bytes) => _objects[key] = bytes;

    public Task<byte[]?> TryDownloadAsync(string key, CancellationToken token) =>
        Task.FromResult(_objects.TryGetValue(key, out var bytes) ? bytes : null);
}
