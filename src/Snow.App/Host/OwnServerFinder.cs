using Snow.Content.Servers;
using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.LocalServer.Battlelog;

namespace Snow.App;

internal sealed class OwnServerFinder(SnowSession session, PlayState play, Func<BattlelogGameState?> gameState,
    Action<SnowPlay?> report, CancellationToken stop)
{
    public async Task ReportVuServerAsync(string id, string? gameAddress)
    {
        string? name = null;
        if (gameAddress?.Split(':') is [var ip, var port] && int.TryParse(port, out var p))
        {
            try
            {
                var bflist = new BflistClient();
                name = (await bflist.GetServerAsync(BfGame.Vu, ip, p, stop).ConfigureAwait(false))?.Name;
            }
            catch (Exception) when (!stop.IsCancellationRequested) { }
        }
        if (name is { Length: > 0 }) ServerBookmarks.NameRecent("vu", id, name);
        else name = ServerBookmarks.NameOf("vu", id);
        var known = play.Sessions.LastOrDefault(r => r.Game.Id == "vu")?.Server;
        if (known is { Game: "vu" } current && current.Server == id && (name is null || current.ServerName == name)) return;
        report(new SnowPlay("vu", id, name));
    }

    private static readonly TimeSpan VuFirstLook = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan VuEvery = TimeSpan.FromSeconds(60);
    private int _followingVu;

    public async Task FollowVuAsync()
    {
        if (Interlocked.Exchange(ref _followingVu, 1) == 1) return;
        try
        {
            var names = await OwnNamesAsync().ConfigureAwait(false);
            if (names.Count == 0) return;
            string? reported = null;
            var bflist = new BflistClient();
            await Task.Delay(VuFirstLook, stop).ConfigureAwait(false);
            while (play.Sessions.Any(r => r.Game.Id == "vu"))
            {
                BflistServer? server = null;
                foreach (var name in names)
                {
                    try { server = await bflist.FindPlayerServerAsync(BfGame.Vu, name, stop).ConfigureAwait(false); }
                    catch (HttpRequestException) { }
                    if (server is not null) break;
                }
                if (server is not null && server.Guid != reported)
                {
                    reported = server.Guid;
                    ServerBookmarks.NameRecent("vu", server.Guid, server.Name);
                    report(new SnowPlay("vu", server.Guid, server.Name));
                }
                else if (server is null && reported is not null)
                {
                    reported = null;
                    if (play.Server is { Game: "vu" }) report(null);
                }
                await Task.Delay(VuEvery, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException) { }
        finally { Interlocked.Exchange(ref _followingVu, 0); }
    }

    private async Task<IReadOnlyList<string>> OwnNamesAsync()
    {
        var names = new List<string>();
        if ((await session.GetAccountAsync(stop).ConfigureAwait(false))?.DisplayName is { Length: > 0 } eaName) names.Add(eaName);
        if (await session.GetAccessTokenAsync(stop).ConfigureAwait(false) is { } token &&
            (await BattlelogSession.GetPersonaAsync(token, stop).ConfigureAwait(false)).PersonaName is { Length: > 0 } soldier &&
            !names.Contains(soldier, StringComparer.OrdinalIgnoreCase))
            names.Add(soldier);
        return names;
    }

    private static readonly TimeSpan FollowEvery = TimeSpan.FromSeconds(60);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _following = new();

    public async Task FindAsync(GameProfile profile, bool alreadyRunning = false)
    {
        if (profile.Id is not ("bf3" or "bf4" or "bfh")) return;
        if (!_following.TryAdd(profile.Id, 0)) return;
        var game = profile.Id switch { "bf3" => BfGame.Bf3, "bf4" => BfGame.Bf4, _ => BfGame.Bfh };
        try
        {
            var token = await session.GetAccessTokenAsync(stop).ConfigureAwait(false);
            if (token is null) return;
            var (personaId, personaName) = await BattlelogSession.GetPersonaAsync(token, stop).ConfigureAwait(false);
            if (gameState() is { } state) state.PersonaId = personaId;
            if (personaName is null) return;

            bool Running() => play.Sessions.Any(r => r.Game.Id == profile.Id);
            void Found(string guid, string? name)
            {
                if (play.Server is { } current && current.Game == profile.Id && current.Server.Equals(guid, StringComparison.OrdinalIgnoreCase)) return;
                gameState()?.ReportOnServer();
                report(new SnowPlay(profile.Id, guid, name, personaId));
            }

            var started = alreadyRunning ? DateTimeOffset.MinValue : DateTimeOffset.UtcNow.AddSeconds(-5);
            var bflist = new BflistClient();
            BattlelogSession? battlelog = null;
            try
            {
                try { battlelog = await BattlelogSession.CreateAsync(token, stop).ConfigureAwait(false); }
                catch (HttpRequestException) { }
                var until = DateTime.UtcNow.AddMinutes(3);
                for (var round = 1; DateTime.UtcNow < until; round++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(4), stop).ConfigureAwait(false);
                    if (!Running()) return;
                    if (battlelog is not null)
                    {
                        try
                        {
                            var server = await BattlelogPresence.PlayingServerAsync(battlelog, profile.Id, personaName, stop).ConfigureAwait(false);
                            if (server is not null && (server.PersonaId is null || server.PersonaId == personaId) &&
                                (server.UpdatedAt is null || server.UpdatedAt >= started))
                            {
                                Found(server.Guid, server.Name);
                                break;
                            }
                        }
                        catch (HttpRequestException) { }
                    }
                    if ((round % 5 == 0 || (alreadyRunning && round == 1)) &&
                        await bflist.FindPlayerServerAsync(game, personaName, stop).ConfigureAwait(false) is { } listed)
                    {
                        Found(listed.Guid, listed.Name);
                        break;
                    }
                }
            }
            finally { battlelog?.Dispose(); }

            while (Running())
            {
                await Task.Delay(FollowEvery, stop).ConfigureAwait(false);
                if (!Running()) return;
                try
                {
                    if (await bflist.FindPlayerServerAsync(game, personaName, stop).ConfigureAwait(false) is { Guid.Length: > 0 } server)
                        Found(server.Guid, server.Name);
                }
                catch (HttpRequestException) { }
            }
        }
        catch (Exception) when (!stop.IsCancellationRequested) { }
        finally { _following.TryRemove(profile.Id, out _); }
    }
}
