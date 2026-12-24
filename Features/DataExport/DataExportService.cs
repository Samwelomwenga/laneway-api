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
}

public sealed class DataExportService(
    ApplicationDbContext context,
    IAuthService auth,
    ExportSlots slots,
    IAttachmentFiles files,
    TimeProvider time) : IDataExportService
{
    public static readonly TimeSpan BusyRetryAfter = TimeSpan.FromSeconds(30);

    private static readonly string Busy =
        $"Too many downloads are running. Try again in {BusyRetryAfter.TotalSeconds:0} seconds.";

    public async Task<DataExportStart> StartAsync(
        Guid userId, Guid sessionId, DataExportWrite write, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(write);

        var check = await auth.CheckPasswordAsync(userId, sessionId, write.Password, PasswordCheckedEndpoint.DataExport);
        if (!check.Response.Success)
        {
            var refused = check.Response;
            return new DataExportStart(
                ApiResponse<object?>.ErrorResponse(refused.Message, refused.StatusCode, refused.Errors),
                check.RetryAfter,
                null);
        }

        if (slots.TryTake() is not { } slot)
        {
            return new DataExportStart(
                ApiResponse<object?>.ErrorResponse(
                    Busy, StatusCodes.Status503ServiceUnavailable, [new ApiError(null, ErrorCodes.ExportsBusy, Busy)]),
                BusyRetryAfter,
                null);
        }

        try
        {
            var contents = await new ExportReader(context).ReadAsync(userId, Random.Shared, token);
            return new DataExportStart(null, null, new DataExportRun(context, files, time, userId, contents, slot));
        }
        catch
        {
            slot.Dispose();
            throw;
        }
    }
}

public sealed class DataExportRun(
    ApplicationDbContext context,
    IAttachmentFiles files,
    TimeProvider time,
    Guid userId,
    ExportContents contents,
    IDisposable slot) : IAsyncDisposable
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
        slot.Dispose();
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
