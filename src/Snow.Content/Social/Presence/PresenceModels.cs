using System.Text.Json;

namespace Snow.Content.Social.Presence;

public enum BasicPresence
{
    None = 0,
    Unknown = 1,
    Offline = 2,
    Online = 3,
    DoNotDisturb = 4,
    Away = 5,
    Invisible = 6,
    Custom = 7,
}

public sealed record FriendPresence(
    string Pd, BasicPresence Basic, string? Game, string? GameOfferId, int Platform, string? ClientType, DateTimeOffset Received,
    SnowPlay? Snow = null)
{
    public string? GameName { get; init; }

    public bool InGame => !string.IsNullOrEmpty(GameOfferId) || !string.IsNullOrEmpty(Game);
}

public sealed record SnowPlay(string Game, string Server, string? ServerName = null, string? PersonaId = null);

public sealed record OwnPresence(BasicPresence Basic, string? GameTitle = null, string? OfferId = null, string? RichPresence = null, SnowPlay? Snow = null);

public sealed class PresenceException(string message, int status = 0) : Exception(message)
{
    public int Status { get; } = status;
}

public static class SnowPlayData
{
    public static string? Write(string? offerId, SnowPlay? play)
    {
        if (string.IsNullOrEmpty(offerId) && play is null) return null;
        var data = new Dictionary<string, object?> { ["gameProductId"] = offerId ?? "", ["version"] = 1 };
        if (play is not null)
            data["snow"] = new Dictionary<string, string?>
            {
                ["game"] = play.Game, ["server"] = play.Server, ["name"] = play.ServerName, ["persona"] = play.PersonaId,
            };
        return JsonSerializer.Serialize(data);
    }

    public static SnowPlay? Read(string? custom)
    {
        if (string.IsNullOrWhiteSpace(custom)) return null;
        try
        {
            using var doc = JsonDocument.Parse(custom);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("snow", out var s) || s.ValueKind != JsonValueKind.Object) return null;
            string? Get(string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return Get("game") is { Length: > 0 } game && Get("server") is { Length: > 0 } server
                ? new SnowPlay(game, server, Get("name"), Get("persona"))
                : null;
        }
        catch (JsonException) { return null; }
    }
}
