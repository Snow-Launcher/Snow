using System.Text.Json;

namespace Snow.Core.Battlelog;

public static class BattlelogPresence
{
    public sealed record PlayingServer(string Guid, string? Name, string? PersonaId, DateTimeOffset? UpdatedAt, int? Game = null);

    public static int? GameCode(string section) => section switch { "bf3" => 2, "bf4" => 2048, "bfh" => 8192, _ => null };

    public static async Task<PlayingServer?> PlayingServerAsync(BattlelogSession session, string section, string userName, CancellationToken cancellationToken)
    {
        var json = await session.GetAjaxAsync($"/{section}/user/{Uri.EscapeDataString(userName)}/", cancellationToken).ConfigureAwait(false);
        return Parse(json) is { } server && (server.Game is null || GameCode(section) is not { } code || server.Game == code) ? server : null;
    }

    public static string? GravatarOf(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(json.AsMemory(start));
            return doc.RootElement.TryGetProperty("context", out var context) && context.TryGetProperty("profileCommon", out var common) &&
                   common.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object &&
                   user.TryGetProperty("gravatarMd5", out var md5) && md5.ValueKind == JsonValueKind.String && md5.GetString() is { Length: 32 } hash
                ? hash : null;
        }
        catch (JsonException) { return null; }
    }

    public static PlayingServer? Parse(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(json.AsMemory(start));
            if (!doc.RootElement.TryGetProperty("context", out var context) ||
                !context.TryGetProperty("profileCommon", out var common) ||
                !common.TryGetProperty("user", out var user) ||
                !user.TryGetProperty("presence", out var presence)) return null;
            if (!presence.TryGetProperty("isPlaying", out var playing) || playing.ValueKind != JsonValueKind.True) return null;
            if (!presence.TryGetProperty("playingMp", out var mp) || mp.ValueKind != JsonValueKind.Object) return null;
            if (!mp.TryGetProperty("serverGuid", out var guid) || guid.GetString() is not { Length: > 0 } g) return null;
            string? Str(string name) => mp.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText() : null;
            DateTimeOffset? updated = presence.TryGetProperty("updatedAt", out var u) && u.ValueKind == JsonValueKind.Number && u.TryGetInt64(out var secs)
                ? DateTimeOffset.FromUnixTimeSeconds(secs) : null;
            int? game = mp.TryGetProperty("game", out var gv) && gv.ValueKind == JsonValueKind.Number && gv.TryGetInt32(out var code) ? code : null;
            return new PlayingServer(g, Str("serverName"), Str("personaId"), updated, game);
        }
        catch (JsonException) { return null; }
    }
}
