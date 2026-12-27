using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed record DataExportStart(ApiResponse<object?>? Refused, TimeSpan? RetryAfter, DataExportRun? Run);

public interface IDataExportService
{
    Task<DataExportStart> StartAsync(Guid userId, Guid sessionId, DataExportWrite write, CancellationToken token);
    Task<ApiResponse<DataExportStatusDto>> StatusAsync(Guid userId, CancellationToken token);
}

public sealed class DataExportService(
    ApplicationDbContext context,
    IAuthService auth,
    Messages messages,
    ExportSlots slots,
    IAttachmentFiles files,
    TimeProvider time) : IDataExportService
{
    public static readonly TimeSpan BusyRetryAfter = TimeSpan.FromSeconds(30);

    private static readonly string Busy =
        $"Too many downloads are running. Try again in {BusyRetryAfter.TotalSeconds:0} seconds.";

    private const string Running = "A download is already running. Wait for it to finish.";

    private static readonly string TooMany =
        $"You can start {ExportAllowance.Starts} downloads a day. Try again after the Retry-After delay.";

    public async Task<DataExportStart> StartAsync(
        Guid userId, Guid sessionId, DataExportWrite write, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(write);

        var held = new List<IDisposable>();
        try
        {
            var reply = await auth.WithProofAsync(
                userId,
                sessionId,
                write.Password,
                PasswordCheckedEndpoint.DataExport,
                (_, _) => ReserveAsync(userId, held, token));
            if (!reply.Response.Success)
            {
                Release(held);
                var refused = reply.Response;
                return new DataExportStart(
                    ApiResponse<object?>.ErrorResponse(refused.Message, refused.StatusCode, refused.Errors),
                    reply.RetryAfter,
                    null);
            }

            var contents = await new ExportReader(context).ReadAsync(userId, Random.Shared, token);
            return new DataExportStart(null, null, new DataExportRun(context, messages, files, time, userId, contents, held));
        }
        catch
        {
            Release(held);
            throw;
        }
    }

    private async Task<AuthReply<bool>> ReserveAsync(Guid userId, List<IDisposable> held, CancellationToken token)
    {
        if (slots.TryHold(userId) is not { } hold)
        {
            return Refuse(Running, StatusCodes.Status409Conflict, ErrorCodes.ExportRunning, retryAfter: null);
        }

        held.Add(hold);
        if (await DailyRetryAfterAsync(userId, token) is { } wait)
        {
            return Refuse(TooMany, StatusCodes.Status429TooManyRequests, ErrorCodes.TooManyExports, wait);
        }

        if (slots.TryTake() is not { } slot)
        {
            return Refuse(Busy, StatusCodes.Status503ServiceUnavailable, ErrorCodes.ExportsBusy, BusyRetryAfter);
        }

        held.Add(slot);
        return AuthReply.Of(ApiResponse<bool>.SuccessResponse(true, "Download reserved"));
    }

    private static void Release(List<IDisposable> held) => held.ForEach(release => release.Dispose());

    private static AuthReply<bool> Refuse(string message, int status, string code, TimeSpan? retryAfter) =>
        new(
            ApiResponse<bool>.ErrorResponse(message, status, [new ApiError(null, code, message)]),
            AuthCookiesChange.None,
            retryAfter);

    public async Task<ApiResponse<DataExportStatusDto>> StatusAsync(Guid userId, CancellationToken token)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var starts = await RecentStartsAsync(userId, now, token);
        var lastCompletedAt = await context.ExportRecords
            .Where(r => r.UserId == userId && r.CompletedAt != null)
            .MaxAsync(r => r.CompletedAt, token);
        return ApiResponse<DataExportStatusDto>.SuccessResponse(new DataExportStatusDto(
            lastCompletedAt,
            ExportAllowance.StartsLeft(starts, now),
            now + ExportAllowance.RetryAfter(starts, now)));
    }

    private async Task<TimeSpan?> DailyRetryAfterAsync(Guid userId, CancellationToken token)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return ExportAllowance.RetryAfter(await RecentStartsAsync(userId, now, token), now);
    }

    private Task<List<DateTime>> RecentStartsAsync(Guid userId, DateTime now, CancellationToken token)
    {
        var since = now - ExportAllowance.Window;
        return context.ExportRecords
            .Where(r => r.UserId == userId && r.StartedAt > since)
            .Select(r => r.StartedAt)
            .ToListAsync(token);
    }
}

public sealed class DataExportRun(
    ApplicationDbContext context,
    Messages messages,
    IAttachmentFiles files,
    TimeProvider time,
    Guid userId,
    ExportContents contents,
    IReadOnlyList<IDisposable> held) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions FileOptions = BuildFileOptions();

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly DateTime _startedAt = Stored(time.GetUtcNow());

    public string FileName => $"laneway-data-export-{_startedAt:yyyy-MM-dd}.zip";

    public async Task WriteAsync(Stream body, CancellationToken token)
    {
        var startedAt = _startedAt;
        var record = new ExportRecord
        {
            Id = Guid.NewGuid(), UserId = userId, StartedAt = startedAt, FormatVersion = ExportLayout.FormatVersion
        };
        context.ExportRecords.Add(record);
        messages.Add(new DataDownloaded(userId, startedAt, contents.Profile.TimeZone, NoPassword: !contents.Profile.PasswordSet));
        await context.SaveChangesAsync(token);

        var entries = 0;
        var counts = new List<ExportManifestFile>();
        var missing = new List<(Guid Id, string Name)>();
        await using var drain = new ZipDrain(body);
        using (var zip = new ZipArchive(drain, ZipArchiveMode.Create, leaveOpen: true))
        {
            async Task AddAsync(string path, byte[] bytes)
            {
                using (var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open())
                {
                    stream.Write(bytes);
                }

                entries++;
                await drain.DrainAsync(token);
            }

            async Task AddJsonAsync<T>(string path, T value, int count)
            {
                await AddAsync(path, JsonSerializer.SerializeToUtf8Bytes(value, FileOptions));
                counts.Add(new ExportManifestFile(path, count));
            }

            await AddJsonAsync(ExportLayout.Profile, contents.Profile, 1);
            await AddJsonAsync(ExportLayout.Sessions, contents.Sessions, contents.Sessions.Count);
            await AddJsonAsync(ExportLayout.Memberships, contents.Memberships, contents.Memberships.Count);
            await AddJsonAsync(ExportLayout.TermsAcceptances, contents.TermsAcceptances, contents.TermsAcceptances.Count);
            await AddJsonAsync(ExportLayout.Workspaces, contents.Workspaces, contents.Workspaces.Count);
            await AddJsonAsync(ExportLayout.Boards, contents.Boards, contents.Boards.Count);
            await AddJsonAsync(ExportLayout.Lists, contents.Lists, contents.Lists.Count);
            await AddJsonAsync(ExportLayout.Cards, contents.Cards, contents.Cards.Count);
            await AddJsonAsync(ExportLayout.Comments, contents.Comments, contents.Comments.Count);

            foreach (var upload in contents.Uploads)
            {
                if (await files.TryDownloadAsync(upload.ObjectKey, token) is { } bytes)
                {
                    await AddAsync(upload.Path, bytes);
                }
                else
                {
                    missing.Add((upload.AttachmentId, upload.Name));
                }
            }

            var gone = missing.Select(file => file.Id).ToHashSet();
            var attachments = contents.Attachments
                .Select(a => gone.Contains(a.Id) ? a with { File = null, Missing = true } : a)
                .ToList();
            await AddJsonAsync(ExportLayout.Attachments, attachments, attachments.Count);
            await AddJsonAsync(ExportLayout.Activity, contents.Activity, contents.Activity.Count);
            await AddJsonAsync(ExportLayout.Deliveries, contents.Deliveries, contents.Deliveries.Count);
            await AddJsonAsync(ExportLayout.InvitesReceived, contents.InvitesReceived, contents.InvitesReceived.Count);
            await AddJsonAsync(ExportLayout.InvitesSent, contents.InvitesSent, contents.InvitesSent.Count);
            await AddJsonAsync(ExportLayout.Suppression, contents.Suppression, contents.Suppression.Count);

            await AddAsync(
                ExportLayout.Readme,
                Utf8.GetBytes(ExportReadme.Write(contents.Username, startedAt, counts, missing)));
            await AddAsync(
                ExportLayout.Manifest,
                JsonSerializer.SerializeToUtf8Bytes(
                    new ExportManifest(ExportLayout.FormatVersion, startedAt, LegalVersions.PrivacyPolicy, counts),
                    FileOptions));
        }

        await drain.DrainAsync(token);
        await body.FlushAsync(token);
        var completedAt = Stored(time.GetUtcNow());
        await context.ExportRecords
            .Where(r => r.Id == record.Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.CompletedAt, completedAt)
                .SetProperty(r => r.FileCount, entries), token);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var release in held)
        {
            release.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static DateTime Stored(DateTimeOffset now)
    {
        var ticks = now.UtcTicks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
    }

    private static JsonSerializerOptions BuildFileOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        };
        JsonSettings.Apply(options);
        return options;
    }
}
