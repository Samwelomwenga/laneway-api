using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Supabase.Storage;
using Supabase.Storage.Interfaces;
using Testcontainers.PostgreSql;
using Xunit;

[assembly: AssemblyFixture(typeof(Laneway.Api.Tests.TestStack))]

namespace Laneway.Api.Tests;

public sealed class TestStack : IAsyncLifetime
{
    public const string BucketName = "attachments-test";

    private const string TemplateDatabase = "laneway_template";

    // DROP DATABASE forces a checkpoint, and every test drops one. The data is thrown away, so the flags skip the
    // disk flushes those checkpoints would wait on.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18")
        .WithDatabase(TemplateDatabase)
        .WithCommand("-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off")
        .Build();

    private readonly IConfiguration _configuration = new ConfigurationBuilder()
        .AddUserSecrets(typeof(TestStack).Assembly)
        .AddEnvironmentVariables()
        .Build();

    private readonly Lazy<Task> _bucket;

    public TestStack() => _bucket = new(PrepareBucketAsync);

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await MigrateTemplateAsync();
    }

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    public Task PrepareBucketOnceAsync() => _bucket.Value;

    public async Task<Guid> NewDatabaseAsync()
    {
        var id = Guid.NewGuid();
        await ChangeDatabaseAsync(DatabaseChange.Create, id);
        return id;
    }

    public string ConnectionStringFor(Guid id) => ConnectionStringFor(DatabaseName(id), pooling: true);

    public async Task DropDatabaseAsync(Guid id)
    {
        await using (var pooled = new NpgsqlConnection(ConnectionStringFor(id)))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        await ChangeDatabaseAsync(DatabaseChange.Drop, id);
    }

    private static string DatabaseName(Guid id) => $"test_{id:n}";

    private async Task MigrateTemplateAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(ConnectionStringFor(TemplateDatabase))
            .Options;
        await using var context = new ApplicationDbContext(options);
        await context.Database.MigrateAsync();
    }

    // 'supabase start' reads supabase/config.toml only when the stack comes up, so a stack already
    // running has neither the bucket nor its limit.
    private async Task PrepareBucketAsync()
    {
        using var storage = Storage();

        using var found = await storage.GetAsync($"bucket/{BucketName}");
        if (found.StatusCode != HttpStatusCode.OK)
        {
            using var created = await storage.PostAsJsonAsync("bucket", new
            {
                id = BucketName,
                name = BucketName,
                @public = false,
                file_size_limit = FieldLimits.AttachmentBytes
            });
            created.EnsureSuccessStatusCode();
        }

        using var limited = await storage.PutAsJsonAsync($"bucket/{BucketName}", new
        {
            id = BucketName,
            @public = false,
            file_size_limit = FieldLimits.AttachmentBytes
        });
        limited.EnsureSuccessStatusCode();

        await EmptyBucketAsync();
    }

    // The objects go one by one, because the stack's own empty route queues the work for up to an hour.
    private async Task EmptyBucketAsync()
    {
        var bucket = new Client(StorageUrl(), StorageHeaders()).From(BucketName);
        var keys = await KeysAsync(bucket, string.Empty);
        if (keys.Count > 0)
        {
            await bucket.Remove(keys);
        }
    }

    // Storage lists one prefix at a time, a page at a time, and reports a folder as an entry with no id.
    private static async Task<List<string>> KeysAsync(IStorageFileApi<FileObject> bucket, string prefix)
    {
        const int pageSize = 1000;

        var keys = new List<string>();
        for (var offset = 0; ; offset += pageSize)
        {
            var page = await bucket.List(prefix, new SearchOptions { Limit = pageSize, Offset = offset }) ?? [];
            foreach (var listed in page)
            {
                var key = prefix.Length == 0 ? listed.Name! : $"{prefix}/{listed.Name}";
                if (listed.Id is null)
                {
                    keys.AddRange(await KeysAsync(bucket, key));
                }
                else
                {
                    keys.Add(key);
                }
            }

            if (page.Count < pageSize)
            {
                return keys;
            }
        }
    }

    private HttpClient Storage()
    {
        var storage = new HttpClient { BaseAddress = new Uri($"{StorageUrl()}/") };
        foreach (var (name, value) in StorageHeaders())
        {
            storage.DefaultRequestHeaders.Add(name, value);
        }

        return storage;
    }

    private string StorageUrl()
    {
        var url = _configuration["Supabase:Url"];
        if (string.IsNullOrWhiteSpace(url))
        {
            throw MissingSettings();
        }

        return $"{url.TrimEnd('/')}/storage/v1";
    }

    private Dictionary<string, string> StorageHeaders()
    {
        var key = _configuration["Supabase:ServiceRoleKey"];
        if (string.IsNullOrWhiteSpace(key))
        {
            throw MissingSettings();
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["apikey"] = key,
            ["Authorization"] = $"Bearer {key}"
        };
    }

    private static InvalidOperationException MissingSettings() =>
        new("The test run needs Supabase:Url and Supabase:ServiceRoleKey in user secrets, and "
            + "'supabase start' up on this project's own ports.");

    [SuppressMessage("Security", "CA2100", Justification = "The only input is a database name built from a Guid.")]
    private async Task ChangeDatabaseAsync(DatabaseChange change, Guid id)
    {
        var sql = change == DatabaseChange.Create
            ? $"""CREATE DATABASE "{DatabaseName(id)}" TEMPLATE "{TemplateDatabase}" """
            : $"""DROP DATABASE IF EXISTS "{DatabaseName(id)}" WITH (FORCE)""";
        await using var connection = new NpgsqlConnection(ConnectionStringFor("postgres", pooling: true));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private enum DatabaseChange
    {
        Create,
        Drop
    }

    // The template stays unpooled, because Postgres refuses to copy a database that has a connection open.
    private string ConnectionStringFor(string database, bool pooling = false) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = database,
            Pooling = pooling
        }.ConnectionString;
}

// OpenTelemetry listens for spans and metrics across the whole process, so a test that reads them runs alone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TelemetryCollection
{
    public const string Name = "telemetry";
}
