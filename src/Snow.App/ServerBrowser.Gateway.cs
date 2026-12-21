using System.Text.Json;
using Snow.Content.Servers;
using Snow.Core.Auth;
using Snow.Core.Platform;

namespace Snow.App;

public sealed partial class ServerBrowser
{
    private SpartaGateway? Gateway(string game)
    {
        var account = _session.Store.GetActiveId();
        if (account is null) return null;
        lock (_gatewayLock)
        {
            if (_gatewayAccount != account)
            {
                _gateways.Clear();
                _gatewayAccount = account;
            }
            if (!_gateways.TryGetValue(game, out var gateway))
            {
                gateway = new SpartaGateway(game == "bfv" ? SpartaGame.Bfv : SpartaGame.Bf1, token => _session.GetAuthCodeAsync(SpartaGateway.ClientId, token));
                _gateways[game] = gateway;
            }
            return gateway;
        }
    }

    private async Task<IReadOnlyList<GameServer>> GatewayListAsync(string game, List<string> problems, CancellationToken cancellationToken)
    {
        if (Gateway(game) is not { } gateway)
        {
            problems.Add($"Not signed in: {GameName(game)}'s servers need an EA account (snow login)");
            return Array.Empty<GameServer>();
        }
        try
        {
            return (await gateway.ListPopulatedAsync(cancellationToken).ConfigureAwait(false)).Select(s => FromGateway(game, s)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or SpartaGatewayException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            problems.Add($"EA's Battlefield service didn't answer ({ex.Message})");
            return Array.Empty<GameServer>();
        }
    }

    internal static GameServer FromGateway(string game, SpartaServer s) =>
        new GameServer(game, s.Guid ?? s.GameId, s.Name, "", 0, s.Players, s.MaxPlayers, s.Queue, s.Map, s.MapLabel, s.Mode, s.Password, s.Ranked, null,
            s.Region, s.Country, ServerSource.Gateway, Array.Empty<BflistPlayer>())
        {
            GameId = s.GameId,
            IdKind = s.Guid is null ? ServerIdKind.GameId : ServerIdKind.Guid,
            SpectatorSlots = s.SpectatorSlots > 0 ? s.SpectatorSlots : null,
            QueueSlots = s.QueueSlots > 0 ? s.QueueSlots : null,
            TickRate = s.TickRate,
            Preset = s.Official ? "Official" : s.Preset,
        };

    private async Task<ServerDetails> GatewayDetailsAsync(GameServer server, IReporter? reporter, CancellationToken cancellationToken)
    {
        var gameId = server.GameId;
        SpartaServerDetails? details = null;
        var gateway = Gateway(server.Game);
        if (gateway is not null && gameId is null)
        {
            try
            {
                gameId = (await gateway.ListPopulatedAsync(cancellationToken).ConfigureAwait(false))
                    .FirstOrDefault(s => string.Equals(s.Guid ?? s.GameId, server.Id, StringComparison.OrdinalIgnoreCase))?.GameId;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Finding the server at EA", ex); }
        }
        var playersTask = RosterPlayersAsync(server.Game, gameId, reporter, cancellationToken);
        if (gateway is not null && gameId is not null)
        {
            try { details = await gateway.GetDetailsAsync(gameId, cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Reading the server's details from EA", ex); }
        }
        var (players, problem) = await playersTask.ConfigureAwait(false);
        return GatewayDetails(server, details, players) with { PlayersProblem = problem };
    }

    private async Task<(IReadOnlyList<ServerPlayer> Players, string? Problem)> RosterPlayersAsync(string game, string? gameId, IReporter? reporter, CancellationToken cancellationToken)
    {
        var title = GameName(game);
        if (gameId is null || !long.TryParse(gameId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return (Array.Empty<ServerPlayer>(), "EA didn't say which game this server runs, so its players can't be looked up.");
        try
        {
            return await BlazePlayersAsync(game, id, cancellationToken).ConfigureAwait(false) is { } players
                ? (FromBlaze(players), null)
                : (Array.Empty<ServerPlayer>(), $"EA lists the players only to accounts that own {title}, and none of your saved accounts does.");
        }
        catch (BlazeException ex) when (ex.ErrorCode == BlazeRoster.SignedOut)
        {
            return (Array.Empty<ServerPlayer>(), ex.Message.EndsWith('.') ? ex.Message : ex.Message + ". Open the server again in a moment to retry.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter?.Info($"{title} players: EA's server didn't answer ({ex.Message}).");
            if (ex is not (BlazeException or IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException
                or HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException))
                Fallback.Report(reporter, $"Reading the players from {title}'s server", ex);
            return (Array.Empty<ServerPlayer>(), $"Couldn't get the players from EA ({ex.Message.TrimEnd('.')}). Open the server again in a moment to retry.");
        }
    }

    private async Task<IReadOnlyList<BlazePlayer>?> BlazePlayersAsync(string game, long gameId, CancellationToken cancellationToken)
    {
        var rosterGame = game == "bfv" ? BlazeRosterGame.Bfv : BlazeRosterGame.Bf1;
        var accounts = await _session.Store.ListAsync(cancellationToken).ConfigureAwait(false);
        var active = _session.Store.GetActiveId();
        var inGame = GameProcesses.IsRunning(game) ? active : null;
        List<string> candidates;
        lock (_gatewayLock)
        {
            var notOwned = _rosterNotOwned.TryGetValue(game, out var known) ? known : new HashSet<string>(StringComparer.Ordinal);
            candidates = BlazeCandidates(_rosters.TryGetValue(game, out var open) ? open.Account : null, active, accounts, notOwned, inGame).ToList();
        }
        foreach (var account in candidates)
        {
            BlazeRoster blaze;
            lock (_gatewayLock)
            {
                if (!_rosters.TryGetValue(game, out var open) || open.Account != account)
                {
                    open.Roster?.Dispose();
                    open = (new BlazeRoster(rosterGame, token => _session.GetAuthCodeForAsync(account, rosterGame.ClientId, token)), account);
                    _rosters[game] = open;
                }
                blaze = open.Roster;
            }
            try
            {
                return await blaze.PlayersAsync(gameId, cancellationToken).ConfigureAwait(false);
            }
            catch (BlazeException ex) when (ex.ErrorCode == BlazeRoster.SignedOut && candidates[^1] != account) { }
            catch (BlazeException ex) when (ex.ErrorCode == BlazeRoster.NoEntitlement)
            {
                lock (_gatewayLock)
                {
                    if (!_rosterNotOwned.TryGetValue(game, out var notOwned)) _rosterNotOwned[game] = notOwned = new HashSet<string>(StringComparer.Ordinal);
                    notOwned.Add(account);
                }
            }
        }
        if (inGame is not null)
            throw new BlazeException($"{GameName(game)} is running and signed in to EA's server with your account, which signs Snow out there. Its players show again after you close it.", BlazeRoster.SignedOut);
        return null;
    }

    internal static IEnumerable<string> BlazeCandidates(string? connected, string? active, IEnumerable<AccountSummary> accounts, IReadOnlySet<string> notOwned,
        string? inGame = null)
    {
        var usable = accounts.Where(a => (a.TokenValid || a.Renewable) && a.ReadError is null && !notOwned.Contains(a.Id) && a.Id != inGame).Select(a => a.Id).ToList();
        return new[] { connected, active }.OfType<string>().Where(usable.Contains).Concat(usable).Distinct(StringComparer.Ordinal);
    }

    internal static IReadOnlyList<ServerPlayer> WithBlazeStates(IReadOnlyList<ServerPlayer> players, IReadOnlyList<BlazePlayer> blaze)
    {
        if (blaze.Count == 0) return players;
        var fromBlaze = FromBlaze(blaze).Select(p => p is { State: PlayerState.Playing, Team: 0 } ? p with { State = PlayerState.TeamUnknown } : p).ToList();
        if (players.Count == 0) return fromBlaze;
        var byBlaze = new PlayerIndex(fromBlaze);
        var result = players.Select(p => p.State == PlayerState.TeamUnknown && byBlaze.Find(p) is { State: not PlayerState.TeamUnknown } b
            ? p with { State = b.State, JoinedAt = p.JoinedAt ?? b.JoinedAt } : p).ToList();
        var listed = new PlayerIndex(players);
        result.AddRange(fromBlaze.Where(b => b.State is PlayerState.Joining or PlayerState.Reserved or PlayerState.Queued && listed.Find(b) is null));
        return result;
    }

    internal static IReadOnlyList<ServerPlayer> FromBlaze(IReadOnlyList<BlazePlayer> players) =>
        players.Select(p => new ServerPlayer(p.Name, p.Team, null, 0, 0, 0, p.Ping, p.Rank)
        {
            PersonaId = p.PersonaId > 0 ? p.PersonaId.ToString(CultureInfo.InvariantCulture) : null,
            JoinedAt = p.JoinedAt,
            Premium = p.Premium,
            State = p.Spectator && p.State is BlazePlayerState.Playing or BlazePlayerState.Migrating or BlazePlayerState.Leaving
                ? PlayerState.Spectating : ServerPlayer.StateOf(p.State),
        }).ToList();

    internal static ServerDetails GatewayDetails(GameServer server, SpartaServerDetails? details, IReadOnlyList<ServerPlayer> players)
    {
        if (details is null) return new ServerDetails(server, null, null, Array.Empty<(string, string?)>(), players);
        var live = FromGateway(server.Game, details.Server) with { Friends = server.Friends };
        var current = details.Rotation.ToList().FindIndex(r => string.Equals(r.Map, live.MapLabel, StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Mode, live.Mode, StringComparison.OrdinalIgnoreCase));
        var next = current >= 0 && details.Rotation.Count > 1 ? (current + 1) % details.Rotation.Count : -1;
        var entries = details.Rotation.Select((r, i) => new RotationEntry(r.Map, r.Map, r.Mode, i == current, i == next && i != current)).ToList();
        var rules = new ServerRules(live.Preset, live.TickRate, details.FairFight,
            details.Settings.Select(s => new ServerRule(SpartaGateway.Pretty(s.Name) ?? s.Name, SpartaGateway.Pretty(s.Value) ?? s.Value)).ToList());
        return new ServerDetails(live, details.Server.Description, null, details.Rotation.Select(r => (r.Map, r.Mode)).ToList(), players)
        {
            Rules = rules,
            RotationEntries = entries,
        };
    }
}
