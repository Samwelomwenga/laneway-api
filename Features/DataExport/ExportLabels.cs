using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laneway.Api;

public sealed class ExportLabels
{
    public const string You = "You";

    private readonly Guid _userId;
    private readonly Dictionary<Guid, string> _labels;

    public ExportLabels(Guid userId, IEnumerable<Guid> others, Random random)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(random);

        _userId = userId;
        var shuffled = others.Where(id => id != userId).Distinct().ToArray();
        random.Shuffle(shuffled);
        _labels = shuffled
            .Select((id, index) => (id, label: string.Create(CultureInfo.InvariantCulture, $"Member {index + 1}")))
            .ToDictionary(pair => pair.id, pair => pair.label);
    }

    public string For(Guid id)
    {
        if (id == _userId)
        {
            return You;
        }

        if (!_labels.TryGetValue(id, out var label))
        {
            label = string.Create(CultureInfo.InvariantCulture, $"Member {_labels.Count + 1}");
            _labels[id] = label;
        }

        return label;
    }

    /// <summary>
    /// Copies activity data with every user it names, an object with an id and a username, replaced by its label.
    /// </summary>
    public JsonNode? Relabel(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object when NamedUser(element) is { } id => JsonValue.Create(For(id)),
        JsonValueKind.Object => new JsonObject(element.EnumerateObject()
            .Select(property => KeyValuePair.Create(property.Name, Relabel(property.Value)))),
        JsonValueKind.Array => new JsonArray([.. element.EnumerateArray().Select(Relabel)]),
        _ => JsonValue.Create(element)
    };

    private static Guid? NamedUser(JsonElement element) =>
        element.TryGetProperty("username", out _)
        && element.TryGetProperty("id", out var id)
        && id.ValueKind == JsonValueKind.String
        && id.TryGetGuid(out var userId)
            ? userId
            : null;
}

public static class ExportNames
{
    private static readonly char[] PathCharacters = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    public static string Masked(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        var at = email.LastIndexOf('@');
        if (at < 0)
        {
            return "***";
        }

        var first = at > 0 ? email[..1] : string.Empty;
        return $"{first}***{email[at..]}";
    }

    public static string FilePath(Guid attachmentId, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var kept = new StringBuilder(name.Length);
        foreach (var character in name.Where(c => !char.IsControl(c) && !PathCharacters.Contains(c)))
        {
            kept.Append(character);
        }

        return $"files/{attachmentId}-{kept}";
    }
}
