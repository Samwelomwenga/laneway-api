namespace Laneway.Api;

public interface IAttachmentFiles
{
    /// <summary>
    /// The stored object's bytes, or null when storage no longer has it or won't serve it.
    /// </summary>
    Task<byte[]?> TryDownloadAsync(string key, CancellationToken token);
}
