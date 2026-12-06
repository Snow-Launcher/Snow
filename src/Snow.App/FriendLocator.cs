using System.Text.Json;
using Snow.Content.Servers;
using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;

namespace Snow.App;

public sealed record FriendLocation(
    EaPlayer Friend, string Game, string Server, string? ServerName, string? PersonaId, bool? Password, string Source,
    BflistServer? Details = null);

public sealed class FriendLocator
{
    private static readonly (string Game, string Needle)[] Titles =
        { ("bf4", "Battlefield 4"), ("bfh", "Hardline"), ("bf3", "Battlefield 3") };

    private readonly SnowSession _session;

    public FriendLocator(SnowSession session) => _session = session;

    public static string? GameOf(FriendPresence? presence) =>
        presence?.Snow?.Game ?? (presence?.Game is { } text ? Titles.FirstOrDefault(t => text.Contains(t.Needle, StringComparison.OrdinalIgnoreCase)).Game : null);

    public async Task<IReadOnlyList<FriendLocation>> LocateAsync(IReadOnlyCollection<FriendStatus> friends, IReporter? reporter,
        CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, FriendLocation>();

        foreach (var f in friends)
            if (f.Presence?.Snow is { } play)
                found[f.Player.Pd] = new FriendLocation(f.Player, play.Game, play.Server, play.ServerName, play.PersonaId, null, "snow");

        var rest = friends.Where(f => !found.ContainsKey(f.Player.Pd)).ToList();
        var sections = rest.Select(f => GameOf(f.Presence)).Where(g => g is not null).Cast<string>().Distinct().ToList();
        if (rest.Any(f => f.Presence is null)) sections = new List<string> { "bf3", "bf4", "bfh" };
        if (sections.Count > 0 && await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is { } token)
        {
            BattlelogSession? battlelog = null;
            try { battlelog = await BattlelogSession.CreateAsync(token, cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Finding friends through Battlelog", ex); }
            if (battlelog is not null)
            {
                using var session = battlelog;
                foreach (var section in sections)
                {
                    try
                    {
                        var playing = await BattlelogPlayingAsync(session, section, cancellationToken).ConfigureAwait(false);
                        foreach (var f in rest.Where(f => !found.ContainsKey(f.Player.Pd)))
                            if (NamesOf(f.Player).Select(n => playing.GetValueOrDefault(n.ToLowerInvariant())).FirstOrDefault(p => p is not null) is { } at)
                                found[f.Player.Pd] = new FriendLocation(f.Player, section, at.Server, at.ServerName, at.PersonaId, null, "battlelog");
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        Fallback.Report(reporter, $"Finding friends on Battlelog ({section})", ex);
                    }
                }
            }
        }

        var bflist = new BflistClient();
        foreach (var f in friends.Where(f => !found.ContainsKey(f.Player.Pd) && PresenceBook.IsOnline(f.Presence)))
        {
            var games = GameOf(f.Presence) is { } g ? new[] { g } : new[] { "vu" };
            foreach (var game in games)
            foreach (var name in NamesOf(f.Player))
            {
                BflistServer? server;
                try { server = await bflist.FindPlayerServerAsync(ToBfGame(game), name, cancellationToken).ConfigureAwait(false); }
                catch (HttpRequestException) { server = null; }
                if (server is null) continue;
                found[f.Player.Pd] = new FriendLocation(f.Player, game, server.Guid, server.Name, null, server.Password, "bflist", server);
                goto next;
            }
            next:;
        }
        return found.Values.ToList();
    }

    public static BfGame ToBfGame(string game) => game switch
    {
        "bf3" => BfGame.Bf3,
        "bf4" => BfGame.Bf4,
        "bfh" => BfGame.Bfh,
        _ => BfGame.Vu,
    };

    private static IEnumerable<string> NamesOf(EaPlayer p) =>
        new[] { p.DisplayName, p.Nickname, p.UniqueName }.Where(n => !string.IsNullOrWhiteSpace(n) && !n!.StartsWith("(unnamed", StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase)!;

    private sealed record BattlelogPlaying(string Server, string? ServerName, string? PersonaId);

    public async Task<IReadOnlyDictionary<string, string>> GravatarHashesAsync(CancellationToken cancellationToken = default)
    {
        if (await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is not { } token) return new Dictionary<string, string>();
        try
        {
            using var battlelog = await BattlelogSession.CreateAsync(token, cancellationToken).ConfigureAwait(false);
            return ReadGravatars(await battlelog.GetAjaxAsync("/bf3/comcenter/initComcenter/", cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new Dictionary<string, string>();
        }
    }

    internal static Dictionary<string, string> ReadGravatars(string raw)
    {
        var map = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(raw[Math.Max(0, raw.IndexOf('{'))..]);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return map;
        var context = data.TryGetProperty("context", out var c) ? c : data;
        if (!context.TryGetProperty("friendscomcenter", out var friends) || friends.ValueKind != JsonValueKind.Array) return map;
        foreach (var f in friends.EnumerateArray())
            if (Str(f, "username") is { } name && Str(f, "gravatarMd5") is { Length: 32 } md5)
                map[name.ToLowerInvariant()] = md5;
        return map;
    }

    private static async Task<Dictionary<string, BattlelogPlaying>> BattlelogPlayingAsync(BattlelogSession battlelog, string section, CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, BattlelogPlaying>();
        var raw = await battlelog.GetAjaxAsync($"/{section}/comcenter/initComcenter/", cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(raw);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return map;
        var context = data.TryGetProperty("context", out var c) ? c : data;
        if (!context.TryGetProperty("friendscomcenter", out var friends) || friends.ValueKind != JsonValueKind.Array) return map;
        foreach (var f in friends.EnumerateArray())
        {
            if (Str(f, "username") is not { } name || !f.TryGetProperty("presence", out var presence)) continue;
            if (!presence.TryGetProperty("playingMp", out var mp) || mp.ValueKind != JsonValueKind.Object) continue;
            if (Str(mp, "serverGuid") is { Length: > 0 } guid)
                map[name.ToLowerInvariant()] = new BattlelogPlaying(guid, Str(mp, "serverName"), Str(mp, "personaId"));
        }
        return map;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.ToString(), _ => null }
            : null;
}
