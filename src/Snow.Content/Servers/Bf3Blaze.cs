using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Snow.Content.Servers;

public sealed record Bf3BlazeServer(long GameId, string Guid, string Name, int MaxPlayers, IReadOnlyList<BlazePlayer> Players)
{
    public string? Map { get; init; }
    public string? Mode { get; init; }
    public bool Password { get; init; }
    public bool? PunkBuster { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public string? Preset { get; init; }
    public int QueueSlots { get; init; }

    public int Playing => Players.Count(p => p.State is BlazePlayerState.Playing or BlazePlayerState.Migrating or BlazePlayerState.Leaving);
    public int Joining => Players.Count(p => p.State == BlazePlayerState.Connecting);
    public int Reserved => Players.Count(p => p.State == BlazePlayerState.Reserved);
    public int Queued => Players.Count(p => p.State == BlazePlayerState.Queued);
}

public sealed record Bf3SignIn(string Token, long PersonaId);

public sealed class Bf3Blaze : IDisposable
{
    private const string ServiceName = "battlefield-3-pc";
    private const string RedirectorHost = "gosredirector.ea.com";
    private const int RedirectorPort = 42127;
    private const string GameVersion = "69";
    private const int Batch = 100;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private readonly Func<CancellationToken, Task<Bf3SignIn?>> _signIn;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<Bf3BlazeServer>? _last;
    private DateTimeOffset _lastAt;
    private DateTimeOffset _refusedUntil;

    public Bf3Blaze(Func<CancellationToken, Task<Bf3SignIn?>> signIn, TimeProvider? time = null)
    {
        _signIn = signIn;
        _time = time ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<Bf3BlazeServer>> ListAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_last is { } kept && _time.GetUtcNow() - _lastAt < KeepFor) return kept;
            if (_time.GetUtcNow() < _refusedUntil) throw new BlazeException("Battlefield 3's server refused Snow's sign-in a moment ago; trying again later.");
            var signIn = await _signIn(token).ConfigureAwait(false) ?? throw new BlazeException("Battlelog gave no Battlefield 3 sign-in token.");
            var (host, port) = await LookUpAsync(token).ConfigureAwait(false);
            await using var connection = await Fire1Connection.OpenAsync(host, port, token).ConfigureAwait(false);
            await connection.CallAsync(9, 7, PreAuth(), token).ConfigureAwait(false);
            try
            {
                await connection.CallAsync(1, 0x32, new Heat2Writer().String("AUTH", signIn.Token).Int("PID", signIn.PersonaId).Int("TYPE", 2).ToArray(), token).ConfigureAwait(false);
            }
            catch (BlazeException)
            {
                _refusedUntil = _time.GetUtcNow() + RetryAfter;
                throw;
            }
            var gameIds = await SnapshotAsync(connection, token).ConfigureAwait(false);
            var servers = new List<Bf3BlazeServer>(gameIds.Count);
            foreach (var chunk in gameIds.Chunk(Batch))
                servers.AddRange(ReadServers(await connection.CallAsync(4, 103, new Heat2Writer().IntList("GIDL", chunk).ToArray(), token).ConfigureAwait(false)));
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

    private static byte[] PreAuth() => new Heat2Writer()
        .Struct("CDAT", new Heat2Writer().Int("IITO", 0).Int("LANG", 0x656e5553).String("SVCN", ServiceName).Int("TYPE", 0))
        .Struct("CINF", new Heat2Writer().String("BSDK", "3.15.0.0").String("CLNT", "Battlefield 3").String("CVER", "1.6.0.1")
            .String("ENV", "prod").Int("LOC", 0x656e5553).String("PLAT", "Windows"))
        .Struct("FCCR", new Heat2Writer().String("CFID", "BlazeSDK"))
        .ToArray();

    private static async Task<IReadOnlyList<long>> SnapshotAsync(Fire1Connection connection, CancellationToken token)
    {
        var reply = await connection.CallAsync(4, 100, new Heat2Writer().String("DNAM", "RSPGameBrowser").String("GVER", GameVersion)
            .Int("LCAP", 5000).Int("IGNO", 0).ToArray(), token).ConfigureAwait(false);
        if (reply.GetValueOrDefault("NGD") is not long count || count == 0) return Array.Empty<long>();
        var list = reply.GetValueOrDefault("GLID") as long?;
        var ids = new List<long>();
        while (true)
        {
            var (component, command, update) = await connection.NextNotificationAsync(token).ConfigureAwait(false);
            if (component != 4 || command != 201 || (list is { } wanted && update.GetValueOrDefault("GLID") is long id && id != wanted)) continue;
            ids.AddRange(ReadGameIds(update));
            if (update.GetValueOrDefault("DONE") is long done && done != 0) return ids;
        }
    }

    internal static IEnumerable<long> ReadGameIds(Dictionary<string, object?> update) =>
        (update.GetValueOrDefault("UPDT") as List<object?> ?? [])
            .OfType<Dictionary<string, object?>>()
            .Select(e => e.GetValueOrDefault("GAM") is Dictionary<string, object?> game && game.GetValueOrDefault("GID") is long id ? id : 0)
            .Where(id => id > 0);

    internal static IReadOnlyList<Bf3BlazeServer> ReadServers(Dictionary<string, object?> reply)
    {
        var servers = new List<Bf3BlazeServer>();
        foreach (var entry in (reply.GetValueOrDefault("LGAM") as List<object?> ?? []).OfType<Dictionary<string, object?>>())
        {
            if (entry.GetValueOrDefault("GAME") is not Dictionary<string, object?> game || game.GetValueOrDefault("GID") is not long id ||
                game.GetValueOrDefault("PGID") is not string { Length: > 0 } guid) continue;
            var attributes = game.GetValueOrDefault("ATTR") as Dictionary<object, object?> ?? new();
            string? Text(string key) => attributes.GetValueOrDefault(key) is string { Length: > 0 } value ? value : null;
            var capacity = game.GetValueOrDefault("CAP") is List<object?> { Count: > 0 } caps && caps[0] is long max ? (int)max : 0;
            var roster = entry.GetValueOrDefault("PROS") is List<object?> pros ? Bf1Blaze.ReadRoster(pros) : Array.Empty<BlazePlayer>();
            servers.Add(new Bf3BlazeServer(id, guid.ToLowerInvariant(), game.GetValueOrDefault("GNAM") as string ?? "", capacity, roster)
            {
                Map = Text("level"),
                Mode = Text("mode"),
                Password = Text("secret") is not null,
                PunkBuster = Text("punkbuster") is { } pb ? pb.Equals("YES", StringComparison.OrdinalIgnoreCase) : null,
                Region = Text("region"),
                Country = Text("country"),
                Preset = Text("preset"),
                QueueSlots = game.GetValueOrDefault("QCAP") is long queue ? (int)queue : 0,
            });
        }
        return servers;
    }

    internal static (string Host, int Port)? ReadInstance(Dictionary<string, object?> reply) =>
        reply.GetValueOrDefault("ADDR") is Dictionary<string, object?> address && address.Values.FirstOrDefault() is Dictionary<string, object?> value &&
        value.GetValueOrDefault("HOST") is string { Length: > 0 } host && value.GetValueOrDefault("PORT") is long port and > 0 and <= 65535
            ? (host, (int)port) : null;

    private static async Task<(string Host, int Port)> LookUpAsync(CancellationToken token)
    {
        try { return await AskRedirectorAsync(token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            throw new BlazeException($"Couldn't reach EA's redirector ({ex.Message})", ex);
        }
    }

    private static async Task<(string Host, int Port)> AskRedirectorAsync(CancellationToken token)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(RedirectorHost, RedirectorPort, token).ConfigureAwait(false);
        await using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = RedirectorHost,
            EnabledSslProtocols = SslProtocols.Tls12,
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is X509Certificate2 presented && Otg3.Trusts(presented, RedirectorHost, DateTimeOffset.UtcNow),
        };
        if (!OperatingSystem.IsWindows()) options.CipherSuitesPolicy = RedirectorCiphers();
        await ssl.AuthenticateAsClientAsync(options, token).ConfigureAwait(false);
        var body = new Heat2Writer().String("BSDK", "3.15.0.0").String("CLNT", "Battlefield 3").Int("CLTP", 0).String("CSKU", "")
            .String("CVER", "1.6.0.1").String("DSDK", "8.14.0.0").String("ENV", "prod").Int("LOC", 0x656e5553).String("NAME", ServiceName)
            .String("PLAT", "Windows").String("PROF", "standardSecure_v3").ToArray();
        await ssl.WriteAsync(Fire1Connection.Frame(5, 1, 1, body), token).ConfigureAwait(false);
        var header = new byte[Fire1Connection.HeaderSize];
        await ssl.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var payload = new byte[BinaryPrimitives.ReadUInt16BigEndian(header)];
        await ssl.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return ReadInstance(Heat2Reader.Read(payload)) ?? throw new BlazeException("EA's redirector didn't say where Battlefield 3's server is.");
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static CipherSuitesPolicy RedirectorCiphers() => new([
        TlsCipherSuite.TLS_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_RSA_WITH_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_RSA_WITH_AES_256_CBC_SHA,
        TlsCipherSuite.TLS_RSA_WITH_AES_128_CBC_SHA,
    ]);
}

internal sealed class Fire1Connection : IAsyncDisposable
{
    public const int HeaderSize = 12;
    private readonly Ssl3Connection _ssl;
    private readonly Queue<(ushort Component, ushort Command, Dictionary<string, object?> Body)> _notifications = new();
    private ushort _message;

    private Fire1Connection(Ssl3Connection ssl) => _ssl = ssl;

    public static async Task<Fire1Connection> OpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            return new Fire1Connection(await Ssl3Connection.OpenAsync(host, port, c => Otg3.Trusts(c, host, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            throw new BlazeException($"Couldn't connect to Battlefield 3's server ({ex.Message})", ex);
        }
    }

    internal static byte[] Frame(ushort component, ushort command, ushort number, byte[] body)
    {
        var frame = new byte[HeaderSize + body.Length];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)body.Length);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), component);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), command);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(10), number);
        body.CopyTo(frame, HeaderSize);
        return frame;
    }

    public async Task<Dictionary<string, object?>> CallAsync(ushort component, ushort command, byte[] body, CancellationToken cancellationToken)
    {
        var number = ++_message;
        await _ssl.WriteAsync(Frame(component, command, number, body), cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var (header, fields) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (header.Kind == 2)
            {
                _notifications.Enqueue((header.Component, header.Command, fields));
                continue;
            }
            if (header.Number != number) continue;
            if (header.Kind == 3 || header.Error != 0)
                throw new BlazeException($"Battlefield 3's server refused request {component}/{command} (error 0x{header.Error:x4})", header.Error);
            return fields;
        }
    }

    public async Task<(ushort Component, ushort Command, Dictionary<string, object?> Body)> NextNotificationAsync(CancellationToken cancellationToken)
    {
        while (_notifications.Count == 0)
        {
            var (header, fields) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (header.Kind == 2) _notifications.Enqueue((header.Component, header.Command, fields));
        }
        return _notifications.Dequeue();
    }

    private async Task<(Header Header, Dictionary<string, object?> Fields)> ReadAsync(CancellationToken cancellationToken)
    {
        var raw = await _ssl.ReadExactlyAsync(HeaderSize, cancellationToken).ConfigureAwait(false);
        var header = Header.Read(raw);
        var length = header.Length;
        if (header.Extended) length += BinaryPrimitives.ReadUInt16BigEndian(await _ssl.ReadExactlyAsync(2, cancellationToken).ConfigureAwait(false)) << 16;
        if (length > 16 * 1024 * 1024) throw new BlazeException("Battlefield 3's server sent an oversized reply.");
        var payload = await _ssl.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
        try { return (header, Heat2Reader.Read(payload)); }
        catch (FormatException ex) { throw new BlazeException($"Battlefield 3's server sent a reply Snow can't read ({ex.Message})", ex); }
    }

    internal readonly record struct Header(int Length, ushort Component, ushort Command, ushort Error, int Kind, bool Extended, ushort Number)
    {
        public static Header Read(ReadOnlySpan<byte> raw)
        {
            var type = BinaryPrimitives.ReadUInt16BigEndian(raw[8..]);
            return new Header(BinaryPrimitives.ReadUInt16BigEndian(raw), BinaryPrimitives.ReadUInt16BigEndian(raw[2..]), BinaryPrimitives.ReadUInt16BigEndian(raw[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(raw[6..]), type >> 12, (type & 0x10) != 0, BinaryPrimitives.ReadUInt16BigEndian(raw[10..]));
        }
    }

    public ValueTask DisposeAsync() => _ssl.DisposeAsync();
}
