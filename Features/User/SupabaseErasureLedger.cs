using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Supabase.Storage;
using Supabase.Storage.Exceptions;
using Supabase.Storage.Interfaces;

namespace Laneway.Api;

public sealed class SupabaseErasureLedger : IErasureLedger
{
    private const int PageSize = 1000;

    private const string KeyTime = "yyyyMMdd'T'HHmmssfffffff'Z'";

    private readonly IStorageFileApi<FileObject> _bucket;

    public SupabaseErasureLedger(IOptions<AttachmentStorageOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _bucket = AttachmentStorage.ClientFor(options.Value).From(options.Value.LedgerBucketName);
    }

    public async Task WriteAsync(Guid eventId, LedgerEvent entry, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var key = $"{entry.At.ToString(KeyTime, CultureInfo.InvariantCulture)}-{eventId:n}.json";
        var body = JsonSerializer.SerializeToUtf8Bytes(new LedgerObject(
            entry.UserId, entry.Kind == LedgerEventKind.Requested ? Requested : Cancelled, entry.DeletionDate));
        try
        {
            await _bucket.Upload(
                body, key, new Supabase.Storage.FileOptions { ContentType = "application/json", Upsert = false },
                null, false, token);
        }
        catch (SupabaseStorageException written) when (written.Reason == FailureHint.Reason.AlreadyExists)
        {
        }
    }

    public async Task<IReadOnlyList<LedgerEvent>> ReadAsync(CancellationToken token)
    {
        var events = new List<LedgerEvent>();
        foreach (var (key, at) in await KeysAsync())
        {
            var stored = JsonSerializer.Deserialize<LedgerObject>(await _bucket.Download(key, (TransformOptions?)null))
                ?? throw new InvalidOperationException($"The erasure ledger object {key} is empty.");
            var kind = stored.Kind == Requested ? LedgerEventKind.Requested : LedgerEventKind.Cancelled;
            events.Add(new LedgerEvent(stored.UserId, kind, stored.DeletionDate, at));
        }

        return events;
    }

    public async Task<int> RemoveWrittenBeforeAsync(DateTime cutoff, CancellationToken token)
    {
        var old = (await KeysAsync()).Where(listed => listed.At < cutoff).Select(listed => listed.Key).ToList();
        foreach (var batch in old.Chunk(PageSize))
        {
            await _bucket.Remove([.. batch]);
        }

        return old.Count;
    }

    private const string Requested = "requested";

    private const string Cancelled = "cancelled";

    private async Task<List<(string Key, DateTime At)>> KeysAsync()
    {
        var keys = new List<(string, DateTime)>();
        for (var offset = 0; ; offset += PageSize)
        {
            var page = await _bucket.List(string.Empty, new SearchOptions { Limit = PageSize, Offset = offset }) ?? [];
            foreach (var name in page.Where(listed => listed.Id is not null).Select(listed => listed.Name))
            {
                if (name?.Split('-', 2)[0] is { } stamp
                    && DateTime.TryParseExact(
                        stamp, KeyTime, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at))
                {
                    keys.Add((name, at));
                }
            }

            if (page.Count < PageSize)
            {
                return keys;
            }
        }
    }

    private sealed record LedgerObject(Guid UserId, string Kind, DateTime DeletionDate);
}
