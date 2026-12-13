using System.Text.Json;
using System.Text.RegularExpressions;

namespace Snow.Core.Battlelog;

public static partial class BattlelogAccess
{
    public static IReadOnlyList<string> Owned(string page) =>
        List(Games().Match(page), "game").Concat(List(Expansions().Match(page), "expansion")).ToList();

    public static IReadOnlyList<DateTimeOffset> StartedPlayingPosts(string feed)
    {
        try
        {
            using var doc = JsonDocument.Parse(feed);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("feedEvents", out var events) || events.ValueKind != JsonValueKind.Array) return [];
            return events.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("GAMEACCESS", out var access) && access.ValueKind == JsonValueKind.Object)
                .Select(e => e.TryGetProperty("creationDate", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var seconds) ? seconds : 0)
                .Where(seconds => seconds > 0).Order().Select(DateTimeOffset.FromUnixTimeSeconds).ToList();
        }
        catch (JsonException) { return []; }
    }

    private static List<string> List(Match found, string kind)
    {
        if (!found.Success) return [];
        try
        {
            using var doc = JsonDocument.Parse(found.Groups[1].Value);
            return doc.RootElement.EnumerateObject()
                .Select(p => (Id: long.TryParse(p.Name, out var id) ? id : 0, Platforms: p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray().Select(v => v.ToString()).Order(StringComparer.Ordinal).ToList() : []))
                .OrderBy(p => p.Id).Select(p => $"{kind} {p.Id} on {string.Join('+', p.Platforms)}").ToList();
        }
        catch (JsonException) { return []; }
    }

    [GeneratedRegex("""
        "userGames":(\{[^{}]*\})
        """)]
    private static partial Regex Games();

    [GeneratedRegex("""
        "userGameExpansions":(\{[^{}]*\})
        """)]
    private static partial Regex Expansions();
}
