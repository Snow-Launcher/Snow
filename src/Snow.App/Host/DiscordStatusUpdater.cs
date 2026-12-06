using Snow.Content.Servers;
using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;

namespace Snow.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "Only owns a SemaphoreSlim used through WaitAsync, which allocates no handle to free.")]
internal sealed class DiscordStatusUpdater
{
    private readonly SnowSession _session;
    private readonly PlayState _play;
    private readonly Func<SnowSettings> _settings;
    private readonly DiscordPresence _discord;
    private readonly CancellationToken _stop;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Ip, int Port)> _addresses = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, BflistServer> _serverInfo = new();
    private readonly SemaphoreSlim _sending = new(1, 1);

    public DiscordStatusUpdater(SnowSession session, PlayState play, Func<SnowSettings> settings, DiscordPresence discord, CancellationToken stop)
    {
        _session = session;
        _play = play;
        _settings = settings;
        _discord = discord;
        _stop = stop;
        play.Changed += change => _ = UpdateAsync(refreshServer: change == PlayChange.Server);
    }

    public async Task RunAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(60), _stop).ConfigureAwait(false);
                if (_play.Sessions.Count > 0) await UpdateAsync(refreshServer: true).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task UpdateAsync(bool refreshServer)
    {
        if (refreshServer && _settings().ShareServer && _play.Sessions is { Count: > 0 } playing && playing[^1].Server is { } current)
            await RefreshServerInfoAsync(current).ConfigureAwait(false);
        await _sending.WaitAsync(_stop).ConfigureAwait(false);
        try { await _discord.UpdateAsync(Statuses(), _stop).ConfigureAwait(false); }
        finally { _sending.Release(); }
    }

    private List<(Snow.Core.Game.GameProfile, DiscordStatus)> Statuses()
    {
        var sessions = _play.Sessions;
        var share = _settings().ShareServer;
        var main = sessions.Count > 0 ? sessions[^1] : null;
        var statuses = new List<(Snow.Core.Game.GameProfile, DiscordStatus)>();
        foreach (var session in main is null ? [] : new[] { main })
        {
            var server = share ? session.Server : null;
            var info = server is null ? null : _serverInfo.GetValueOrDefault(server.Server);
            var gameText = session.GamePresence?.RichPresence ?? (server is null && session == main ? _play.Activity : null);
            statuses.Add((session.Game, new DiscordStatus(session.Since, server?.ServerName ?? info?.Name, server?.Server,
                Words(info?.GameType), info?.MapLabel ?? info?.Map, info?.NumPlayers, info?.MaxPlayers, gameText, DiscordPresence.BattlelogUrl(server))
                { Pid = GamePid(session.Game.ProcessName), JoinSecret = DiscordJoins.Secret(server) }));
        }
        return statuses;
    }

    private async Task RefreshServerInfoAsync(SnowPlay play)
    {
        if (play.Game == "vu")
        {
            try
            {
                var vuList = new BflistClient();
                var servers = await vuList.ListServersAsync(BfGame.Vu, _stop).ConfigureAwait(false);
                if (servers.FirstOrDefault(s => string.Equals(s.Guid, play.Server, StringComparison.OrdinalIgnoreCase)) is { } vu) _serverInfo[play.Server] = vu;
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException) { }
            return;
        }
        if (play.Game is not ("bf3" or "bf4" or "bfh")) return;
        var game = play.Game switch { "bf3" => BfGame.Bf3, "bf4" => BfGame.Bf4, _ => BfGame.Bfh };
        try
        {
            if (!_addresses.TryGetValue(play.Server, out var address))
            {
                var token = await _session.GetAccessTokenAsync(_stop).ConfigureAwait(false);
                if (token is null) return;
                using var battlelog = await BattlelogSession.CreateAsync(token, _stop).ConfigureAwait(false);
                var json = await battlelog.GetAjaxAsync($"/{play.Game}/servers/show/pc/{play.Server}/x/?json=1&join=true", _stop).ConfigureAwait(false);
                using var doc = System.Text.Json.JsonDocument.Parse(json.AsMemory(Math.Max(0, json.IndexOf('{'))));
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != System.Text.Json.JsonValueKind.Object ||
                    !data.TryGetProperty("ip", out var ip) || !data.TryGetProperty("port", out var port) || !port.TryGetInt32(out var p)) return;
                address = (ip.GetString() ?? "", p);
                _addresses[play.Server] = address;
            }
            var bflist = new BflistClient();
            if (await bflist.GetServerAsync(game, address.Ip, address.Port, _stop).ConfigureAwait(false) is { } server)
                _serverInfo[play.Server] = server;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException or InvalidOperationException) { }
    }

    internal static int? GamePid(string processName)
    {
        var found = Snow.Core.Platform.GameProcesses.Find(processName);
        try { return found.Count > 0 ? found[0].Id : null; }
        finally { foreach (var process in found) process.Dispose(); }
    }

    internal static string? Words(string? camel) =>
        string.IsNullOrWhiteSpace(camel) ? null : System.Text.RegularExpressions.Regex.Replace(camel.Trim(), "(?<=[a-z])(?=[A-Z0-9])", " ");
}
