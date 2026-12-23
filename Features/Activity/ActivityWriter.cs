using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed class ActivityWriter
{
    private static readonly JsonSerializerOptions DataOptions = BuildDataOptions();

    private readonly ApplicationDbContext _context;
    private readonly Actor _actor;

    private ActorRef? _actorRef;

    public ActivityWriter(ApplicationDbContext context, Actor actor)
    {
        _context = context;
        _actor = actor;
    }

    public async Task<ActivityEntry> AddAsync<TData>(
        ActivityType type, ActivityPlace place, Func<ActorRef, TData> data)
    {
        ArgumentNullException.ThrowIfNull(data);

        return Add(type, place, await ActorAsync(), data);
    }

    public ActivityEntry Add<TData>(ActivityType type, ActivityPlace place, ActorRef actor, Func<ActorRef, TData> data)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(data);

        var payload = data(actor);
        var entry = new ActivityEntry
        {
            Id = Guid.NewGuid(),
            Type = type,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actor.Id,
            WorkspaceId = place.WorkspaceId,
            BoardId = place.BoardId,
            ListId = place.ListId,
            CardId = place.CardId,
            FromWorkspaceId = place.FromWorkspaceId,
            FromBoardId = place.FromBoardId,
            FromListId = place.FromListId,
            UserIds = UserIdsOf(actor, payload),
            Data = JsonSerializer.SerializeToDocument(payload, DataOptions)
        };

        _context.ActivityEntries.Add(entry);
        return entry;
    }

    private static Guid[] UserIdsOf<TData>(ActorRef actor, TData payload) =>
        payload is INamesMember named && named.Member.Id != actor.Id ? [actor.Id, named.Member.Id] : [actor.Id];

    private static JsonSerializerOptions BuildDataOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        JsonSettings.Apply(options);
        options.Converters.Add(new WasConverter());
        return options;
    }

    private async Task<ActorRef> ActorAsync() =>
        _actorRef ??= await _context.Users
            .Where(user => user.Id == _actor.Id)
            .Select(user => new ActorRef(user.Id, user.Username, user.FirstName, user.LastName))
            .FirstAsync();
}
