using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Snow.Content.Servers;

public sealed record BlazeServer(long GameId, string Guid, string Name, int MaxPlayers, IReadOnlyList<BlazePlayer> Players)
{
    public string? Map { get; init; }
    public string? Mode { get; init; }
    public bool Password { get; init; }
    public bool? PunkBuster { get; init; }
    public bool? Ranked { get; init; }
    public bool? FairFight { get; init; }
    public int? TickRate { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public string? Preset { get; init; }
    public int QueueSlots { get; init; }
    public int SpectatorSlots { get; init; }
    public int CommanderSlots { get; init; }
    public int InQueue { get; init; }

    public int Playing => Players.Count(p => !p.Commander && !p.Spectator && InGame(p));
    public int Spectators => Players.Count(p => p.Spectator && InGame(p));
    public int Commanders => Players.Count(p => p.Commander && InGame(p));
    public int Joining => Players.Count(p => p.State == BlazePlayerState.Connecting);
    public int Reserved => Players.Count(p => p.State == BlazePlayerState.Reserved);
    public int Queued => Math.Max(InQueue, Players.Count(p => p.State == BlazePlayerState.Queued));

    private static bool InGame(BlazePlayer player) => player.State is BlazePlayerState.Playing or BlazePlayerState.Migrating or BlazePlayerState.Leaving;
}

public sealed record Bf3SignIn(string Token, long PersonaId);

public sealed class BlazeServerList : IDisposable
{
    public const string Bf4ClientId = "GOS-BlazeServer-BF4-PC";
    public const string BfhClientId = "GOS-BlazeServer-HAVANA-PC";
    private const string Fire1Redirector = "gosredirector.ea.com";
    private const int Fire1RedirectorPort = 42127;
    private const int Batch = 50;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private readonly Game _game;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<BlazeServer>? _last;
    private DateTimeOffset _lastAt;
    private DateTimeOffset _refusedUntil;

    private BlazeServerList(Game game, TimeProvider? time)
    {
        _game = game;
        _time = time ?? TimeProvider.System;
    }

    public static BlazeServerList Bf3(Func<CancellationToken, Task<Bf3SignIn?>> signIn, TimeProvider? time = null)
    {
        var client = new Client("Battlefield 3", "battlefield-3-pc", "3.15.0.0", "1.6.0.1");
        return new BlazeServerList(new Game(client, "69", "Battlelog gave no Battlefield 3 sign-in token.",
            token => Fire1RedirectorAsync(client, token),
            async (host, port, token) => new Fire1Connection(
                await Ssl3Connection.OpenAsync(host, port, c => BlazeAuthority.Otg3.Trusts(c, host, DateTimeOffset.UtcNow), token).ConfigureAwait(false), client.Server),
            1, 0x32,
            async token => await signIn(token).ConfigureAwait(false) is { } s
                ? new Heat2Writer().String("AUTH", s.Token).Int("PID", s.PersonaId).Int("TYPE", 2).ToArray() : null), time);
    }

    public static BlazeServerList Bf4(Func<CancellationToken, Task<string?>> authCode, TimeProvider? time = null)
    {
        var client = new Client("Battlefield 4", "battlefield-4-pc", "13.3.1.8.0", "1");
        return new BlazeServerList(new Game(client, "4901", "EA gave no sign-in code for Battlefield 4.",
            token => Fire1RedirectorAsync(client, token),
            async (host, port, token) => new Fire1Connection(
                await TlsBlazeStream.OpenAsync(host, port, TlsBlazeStream.Trusting(BlazeAuthority.Gos2013, host), token).ConfigureAwait(false), client.Server),
            0x23, 0x0a, AuthCodeLogin(authCode)), time);
    }

    public static BlazeServerList Bfh(Func<CancellationToken, Task<string?>> authCode, TimeProvider? time = null)
    {
        var client = new Client("Battlefield Hardline", "battlefield-havana-pc", "13.3.1.8.0", "1");
        return new BlazeServerList(new Game(client, "14211", "EA gave no sign-in code for Battlefield Hardline.",
            token => BlazeRoster.LookUpAsync(BlazeRoster.SharedRedirectorClient, client.Service, client.Title, token),
            async (host, port, token) => new Fire2Connection(
                await TlsBlazeStream.OpenAsync(host, port, TlsBlazeStream.Trusting(BlazeAuthority.Gos2013, host), token).ConfigureAwait(false), client.Server),
            0x23, 0x0a, AuthCodeLogin(authCode)), time);
    }

    private static Func<CancellationToken, Task<byte[]?>> AuthCodeLogin(Func<CancellationToken, Task<string?>> authCode) =>
        async token => await authCode(token).ConfigureAwait(false) is { Length: > 0 } code ? new Heat2Writer().String("AUTH", code).ToArray() : null;

    public async Task<IReadOnlyList<BlazeServer>> ListAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_last is { } kept && _time.GetUtcNow() - _lastAt < KeepFor) return kept;
            if (_time.GetUtcNow() < _refusedUntil) throw new BlazeException($"{_game.Client.Server} refused Snow's sign-in a moment ago; trying again later.");
            var login = await _game.Login(token).ConfigureAwait(false) ?? throw new BlazeException(_game.NoLogin);
            var (host, port) = await _game.LookUp(token).ConfigureAwait(false);
            await using var connection = await OpenAsync(host, port, token).ConfigureAwait(false);
            await connection.CallAsync(9, 7, PreAuth(_game.Client), token).ConfigureAwait(false);
            try { await connection.CallAsync(_game.LoginComponent, _game.LoginCommand, login, token).ConfigureAwait(false); }
            catch (BlazeException)
            {
                _refusedUntil = _time.GetUtcNow() + RetryAfter;
                throw;
            }
            var queues = await SnapshotAsync(connection, _game.Version, token).ConfigureAwait(false);
            var servers = new List<BlazeServer>(queues.Count);
            foreach (var chunk in queues.Keys.Chunk(Batch))
                servers.AddRange(ReadServers(await connection.CallAsync(4, 103, new Heat2Writer().IntList("GIDL", chunk).ToArray(), token).ConfigureAwait(false))
                    .Select(s => s with { InQueue = queues.GetValueOrDefault(s.GameId) }));
            _last = servers;
            _lastAt = _time.GetUtcNow();
            return servers;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private async Task<IBlazeChannel> OpenAsync(string host, int port, CancellationToken token)
    {
        try { return await _game.Open(host, port, token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            throw new BlazeException($"Couldn't connect to {_game.Client.Server} ({ex.Message})", ex);
        }
    }

    private static byte[] PreAuth(Client client) => new Heat2Writer()
        .Struct("CDAT", new Heat2Writer().Int("IITO", 0).Int("LANG", 0x656e5553).String("SVCN", client.Service).Int("TYPE", 0))
        .Struct("CINF", new Heat2Writer().String("BSDK", client.Sdk).String("CLNT", client.Title).String("CVER", client.Version)
            .String("ENV", "prod").Int("LOC", 0x656e5553).String("PLAT", "Windows"))
        .Struct("FCCR", new Heat2Writer().String("CFID", "BlazeSDK"))
        .ToArray();

    private static async Task<Dictionary<long, int>> SnapshotAsync(IBlazeChannel connection, string version, CancellationToken token)
    {
        var reply = await connection.CallAsync(4, 100, new Heat2Writer().String("DNAM", "RSPGameBrowser").String("GVER", version)
            .Int("LCAP", 5000).Int("IGNO", 0).ToArray(), token).ConfigureAwait(false);
        var games = new Dictionary<long, int>();
        if (reply.GetValueOrDefault("NGD") is not long count || count == 0) return games;
        var list = reply.GetValueOrDefault("GLID") as long?;
        while (true)
        {
            var (component, command, update) = await connection.NextNotificationAsync(token).ConfigureAwait(false);
            if (component != 4 || command != 201 || (list is { } wanted && update.GetValueOrDefault("GLID") is long id && id != wanted)) continue;
            foreach (var (game, queue) in ReadGames(update)) games[game] = queue;
            if (update.GetValueOrDefault("DONE") is long done && done != 0) return games;
        }
    }

    internal static IEnumerable<(long Id, int Queue)> ReadGames(Dictionary<string, object?> update) =>
        (update.GetValueOrDefault("UPDT") as List<object?> ?? [])
            .OfType<Dictionary<string, object?>>()
            .Select(e => e.GetValueOrDefault("GAM") as Dictionary<string, object?>)
            .Where(game => game?.GetValueOrDefault("GID") is long and > 0)
            .Select(game => ((long)game!["GID"]!, game.GetValueOrDefault("QCNT") is long queue and > 0 ? (int)queue : 0));

    internal static IReadOnlyList<BlazeServer> ReadServers(Dictionary<string, object?> reply)
    {
        var servers = new List<BlazeServer>();
        foreach (var entry in (reply.GetValueOrDefault("LGAM") as List<object?> ?? []).OfType<Dictionary<string, object?>>())
        {
            if (entry.GetValueOrDefault("GAME") is not Dictionary<string, object?> game || game.GetValueOrDefault("GID") is not long id ||
                game.GetValueOrDefault("PGID") is not string { Length: > 0 } guid) continue;
            var attributes = game.GetValueOrDefault("ATTR") as Dictionary<object, object?> ?? new();
            string? Text(string key) => attributes.GetValueOrDefault(key) is string { Length: > 0 } value ? value : null;
            bool? YesNo(string key) => Text(key) is { } value ? value.Equals("YES", StringComparison.OrdinalIgnoreCase) : null;
            var caps = game.GetValueOrDefault("CAP") as List<object?> ?? [];
            int Cap(int index) => index < caps.Count && caps[index] is long value ? (int)value : 0;
            var roles = Roles(game);
            var commanders = roles.GetValueOrDefault("commander");
            var roster = entry.GetValueOrDefault("PROS") is List<object?> pros
                ? BlazeRoster.ReadRoster(pros, teamless: game.GetValueOrDefault("TIDS") is not List<object?> { Count: >= 2 }) : Array.Empty<BlazePlayer>();
            servers.Add(new BlazeServer(id, guid.ToLowerInvariant(), game.GetValueOrDefault("GNAM") as string ?? "",
                roles.GetValueOrDefault("soldier") is > 0 and var soldiers ? soldiers : Cap(0) - commanders, roster)
            {
                Map = Text("level"),
                Mode = Text("mode"),
                Password = Text("secret") is not null,
                PunkBuster = YesNo("punkbuster"),
                FairFight = YesNo("fairfight"),
                Ranked = Text("servertype")?.ToUpperInvariant() switch
                {
                    "RANKED" or "OFFICIAL" => true,
                    "UNRANKED" => false,
                    _ => null,
                },
                TickRate = int.TryParse(Text("tickRate"), NumberStyles.None, CultureInfo.InvariantCulture, out var tick) && tick > 0 ? tick : null,
                Region = Text("region"),
                Country = Text("country"),
                Preset = Text("preset"),
                QueueSlots = game.GetValueOrDefault("QCAP") is long queue ? (int)queue : 0,
                SpectatorSlots = Cap(2) + Cap(3),
                CommanderSlots = commanders,
            });
        }
        return servers;
    }

    private static Dictionary<string, int> Roles(Dictionary<string, object?> game)
    {
        var roles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (game.GetValueOrDefault("RNFO") is Dictionary<string, object?> info && info.GetValueOrDefault("CRIT") is Dictionary<object, object?> criteria)
            foreach (var (name, role) in criteria)
                if (name is string key && role is Dictionary<string, object?> r && r.GetValueOrDefault("RCAP") is long cap) roles[key] = (int)cap;
        return roles;
    }

    internal static (string Host, int Port)? ReadInstance(Dictionary<string, object?> reply) =>
        reply.GetValueOrDefault("ADDR") is Dictionary<string, object?> address && address.Values.FirstOrDefault() is Dictionary<string, object?> value &&
        value.GetValueOrDefault("HOST") is string { Length: > 0 } host && value.GetValueOrDefault("PORT") is long port and > 0 and <= 65535
            ? (host, (int)port) : null;

    private static async Task<(string Host, int Port)> Fire1RedirectorAsync(Client client, CancellationToken token)
    {
        try
        {
            await using var redirector = new Fire1Connection(await TlsBlazeStream.OpenAsync(Fire1Redirector, Fire1RedirectorPort,
                TlsBlazeStream.Trusting(BlazeAuthority.Otg3, Fire1Redirector), token).ConfigureAwait(false), "EA's redirector");
            var reply = await redirector.CallAsync(5, 1, new Heat2Writer().String("BSDK", client.Sdk).String("CLNT", client.Title).Int("CLTP", 0)
                .String("CSKU", "").String("CVER", client.Version).String("DSDK", "8.14.0.0").String("ENV", "prod").Int("LOC", 0x656e5553)
                .String("NAME", client.Service).String("PLAT", "Windows").String("PROF", "standardSecure_v3").ToArray(), token).ConfigureAwait(false);
            return ReadInstance(reply) ?? throw new BlazeException($"EA's redirector didn't say where {client.Server} is.");
        }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            throw new BlazeException($"Couldn't reach EA's redirector ({ex.Message})", ex);
        }
    }

    private sealed record Client(string Title, string Service, string Sdk, string Version)
    {
        public string Server => $"{Title}'s server";
    }

    private sealed record Game(
        Client Client, string Version, string NoLogin,
        Func<CancellationToken, Task<(string Host, int Port)>> LookUp,
        Func<string, int, CancellationToken, Task<IBlazeChannel>> Open,
        ushort LoginComponent, ushort LoginCommand,
        Func<CancellationToken, Task<byte[]?>> Login);
}
