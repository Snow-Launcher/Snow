using System.Buffers.Binary;
using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;

namespace Snow.Content.Servers;

public enum BlazePlayerState
{
    Reserved = 0,
    Queued = 1,
    Connecting = 2,
    Migrating = 3,
    Playing = 4,
    Leaving = 5,
}

public sealed record BlazePlayer(string Name, long PersonaId, int Team, int Rank, int? Ping, BlazePlayerState State)
{
    public DateTimeOffset? JoinedAt { get; init; }

    public bool Premium { get; init; }
}

public sealed class BlazeException : Exception
{
    public BlazeException() { }
    public BlazeException(string message) : base(message) { }
    public BlazeException(string message, Exception inner) : base(message, inner) { }
    public BlazeException(string message, long errorCode) : base(message) => ErrorCode = errorCode;

    public long ErrorCode { get; }
}

public sealed class Bf1Blaze : IDisposable
{
    public const string ClientId = "GOS-BlazeServer-BFTUN-PC";
    private const string ServiceName = "battlefield-1-pc";
    public const long NoEntitlement = 0x003f0001;
    private const string RedirectorThumbprint = "28E13397752F29176C2797D3039A389A871602E8B0705E4E87B3B652ED86BCCE";
    private const string GosCertificateAuthority = "MIIFVTCCBD2gAwIBAgIJAK+NJsjYxWDQMA0GCSqGSIb3DQEBCwUAMIHMMScwJQYDVQQDEx5HT1MgMjAxNSBDZXJ0aWZpY2F0ZSBBdXRob3JpdHkxCzAJBgNVBAYTAlVTMRMwEQYDVQQIEwpDYWxpZm9ybmlhMRUwEwYDVQQHEwxSZWR3b29kIENpdHkxHjAcBgNVBAoTFUVsZWN0cm9uaWMgQXJ0cywgSW5jLjEdMBsGA1UECxMUR2xvYmFsIE9ubGluZSBTdHVkaW8xKTAnBgkqhkiG9w0BCQEWGkdPU0RpcnR5c29ja1N1cHBvcnRAZWEuY29tMB4XDTE5MTAwNTE2NDAzNloXDTMwMDEwMTE2NDAzNlowgcwxJzAlBgNVBAMTHkdPUyAyMDE1IENlcnRpZmljYXRlIEF1dGhvcml0eTELMAkGA1UEBhMCVVMxEzARBgNVBAgTCkNhbGlmb3JuaWExFTATBgNVBAcTDFJlZHdvb2QgQ2l0eTEeMBwGA1UEChMVRWxlY3Ryb25pYyBBcnRzLCBJbmMuMR0wGwYDVQQLExRHbG9iYWwgT25saW5lIFN0dWRpbzEpMCcGCSqGSIb3DQEJARYaR09TRGlydHlzb2NrU3VwcG9ydEBlYS5jb20wggEiMA0GCSqGSIb3DQEBAQUAA4IBDwAwggEKAoIBAQDMbVS29OSE5yB2AteXSHV+fvtDnD2hlkfBXQeLMHO/nf51lFUh0Ih0Zkyit/6fwDvwYKDbCDMrbvgCBbmHnaxl1QadBejRtvXefaWkfYrLmTG2hZuizjnijGWqB/wVMwcA0XIVEw2HD1yiXtDVv9kDMmKv9e9TNqg02raj7FxqwGf4vjefs8gt8DZKb2sG7reF8n9zbAGEg+TaRtAjmm3xd3wFgZBPakSDeDtxrRLASMhzifGYeHu0CEq66FlX4vwprL/1op1PLGTc15IZHMX625LAkEuo6fINlBqyX90zrv9mkJeyqKUb+m9BsoS6UjSXStPHsj/d28mxE4J36GrNAgMBAAGjggE2MIIBMjAdBgNVHQ4EFgQUIG5PT8/9501rZblXMe3TJTAXhkMwggEBBgNVHSMEgfkwgfaAFCBuT0/P/edNa2W5VzHt0yUwF4ZDoYHSpIHPMIHMMScwJQYDVQQDEx5HT1MgMjAxNSBDZXJ0aWZpY2F0ZSBBdXRob3JpdHkxCzAJBgNVBAYTAlVTMRMwEQYDVQQIEwpDYWxpZm9ybmlhMRUwEwYDVQQHEwxSZWR3b29kIENpdHkxHjAcBgNVBAoTFUVsZWN0cm9uaWMgQXJ0cywgSW5jLjEdMBsGA1UECxMUR2xvYmFsIE9ubGluZSBTdHVkaW8xKTAnBgkqhkiG9w0BCQEWGkdPU0RpcnR5c29ja1N1cHBvcnRAZWEuY29tggkAr40myNjFYNAwDAYDVR0TBAUwAwEB/zANBgkqhkiG9w0BAQsFAAOCAQEAPlq0C4darcuWmCaQsc7eJlXxF5rw/up+S+jquu6dH7KBMGcCQ62+67PT1SuH5f+ztL03Rxd1F3Qqt5NkQ+wkrw+whizH3QXGGHWfigPys1PhozW85flw66O/swjg9CPYFhw6azGiMZT3VjZOa5M9BS72Fq+GHaCFxrFdF7jyibT4DWHuti76/Qx9TZ/7ShkZhihBivGY8NbcZN5z604NSKgel04F0kzJpNlzoWZ4bPiV7Erf7KmEunzr1fWx2PKoBgiaPsz36TqkENRdwhkw9AJCn2aSnrA08J8h9ELfYrxuEq4gq2bxUXMw9RM3MjBVXlsyG0I+4scbXjp1Draz6g==";
    private static readonly Uri Redirector = new("https://gosca.ea.com:44125/redirector/getServerInstance");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PingAfter = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan CloseAfter = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    private static readonly Lazy<HttpClient> SharedRedirector = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            SslOptions = { RemoteCertificateValidationCallback = (_, certificate, _, _) => IsRedirector(certificate) },
        };
        return new HttpClient(handler) { Timeout = Timeout };
    });

    private static readonly Lazy<X509Certificate2> Authority = new(() => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(GosCertificateAuthority)));

    private readonly Func<CancellationToken, Task<string?>> _authCode;
    private readonly HttpClient _redirector;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ITimer _idle;
    private (string Host, int Port)? _instance;
    private BlazeConnection? _connection;
    private DateTimeOffset _lastUse;
    private DateTimeOffset _refusedUntil;
    private volatile bool _disposed;
    private bool _notOwned;

    public Bf1Blaze(Func<CancellationToken, Task<string?>> authCode, HttpClient? redirector = null, TimeProvider? time = null)
    {
        _authCode = authCode;
        _redirector = redirector ?? SharedRedirector.Value;
        _time = time ?? TimeProvider.System;
        _idle = _time.CreateTimer(_ => CloseIdle(), null, System.Threading.Timeout.InfiniteTimeSpan, System.Threading.Timeout.InfiniteTimeSpan);
    }

    public async Task<IReadOnlyList<BlazePlayer>> PlayersAsync(long gameId, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var body = new Heat2Writer().IntList("GIDL", gameId).ToArray();
            var reused = _connection is not null;
            var connection = await ConnectedAsync(token).ConfigureAwait(false);
            Dictionary<string, object?> reply;
            try { reply = await connection.CallAsync(4, 103, body, token).ConfigureAwait(false); }
            catch (Exception ex) when (reused && !cancellationToken.IsCancellationRequested && ex is IOException or ObjectDisposedException)
            {
                await DropAsync().ConfigureAwait(false);
                connection = await ConnectedAsync(token).ConfigureAwait(false);
                reply = await connection.CallAsync(4, 103, body, token).ConfigureAwait(false);
            }
            Used();
            return ReadPlayers(reply, gameId);
        }
        catch
        {
            if (_connection is { Broken: true }) await DropAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (_disposed) Close();
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _idle.Dispose();
        if (!_gate.Wait(0)) return;
        try { Close(); }
        finally { _gate.Release(); }
    }

    private async Task<BlazeConnection> ConnectedAsync(CancellationToken token)
    {
        if (_connection is { } open)
        {
            if (_time.GetUtcNow() - _lastUse < PingAfter) return open;
            try
            {
                await open.CallAsync(9, 2, [], token).ConfigureAwait(false);
                return open;
            }
            catch (Exception ex) when (ex is IOException or BlazeException or ObjectDisposedException)
            {
                await DropAsync().ConfigureAwait(false);
            }
        }
        if (_notOwned) throw new BlazeException("This account doesn't own Battlefield 1, so its server won't list players.", NoEntitlement);
        if (_time.GetUtcNow() < _refusedUntil) throw new BlazeException("Battlefield 1's server refused Snow a moment ago; trying again later.");
        var (host, port) = _instance ??= await LookUpAsync(token).ConfigureAwait(false);
        var code = await _authCode(token).ConfigureAwait(false) ?? throw new BlazeException("EA gave no sign-in code for Battlefield 1.");
        BlazeConnection connection;
        try { connection = await BlazeConnection.OpenAsync(host, port, token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            _instance = null;
            _refusedUntil = _time.GetUtcNow() + RetryAfter;
            throw new BlazeException($"Couldn't connect to Battlefield 1's server ({ex.Message})", ex);
        }
        try
        {
            await connection.CallAsync(1, 10, new Heat2Writer().String("AUTH", code).EmptyBlob("EXTB").Int("EXTI", 0).ToArray(), token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            if (ex is BlazeException { ErrorCode: NoEntitlement }) _notOwned = true;
            else if (ex is BlazeException) _refusedUntil = _time.GetUtcNow() + RetryAfter;
            throw;
        }
        _connection = connection;
        Used();
        return connection;
    }

    private void Used()
    {
        _lastUse = _time.GetUtcNow();
        if (!_disposed) _idle.Change(CloseAfter, System.Threading.Timeout.InfiniteTimeSpan);
    }

    private void CloseIdle()
    {
        if (!_gate.Wait(0)) return;
        try
        {
            if (_disposed || _connection is null || _time.GetUtcNow() - _lastUse < CloseAfter) return;
            Close();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Close()
    {
        _connection?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _connection = null;
    }

    private async Task DropAsync()
    {
        if (_connection is null) return;
        await _connection.DisposeAsync().ConfigureAwait(false);
        _connection = null;
    }

    internal static IReadOnlyList<BlazePlayer> ReadPlayers(Dictionary<string, object?> reply, long gameId)
    {
        if (reply.GetValueOrDefault("LGAM") is not List<object?> games) return Array.Empty<BlazePlayer>();
        foreach (var game in games.OfType<Dictionary<string, object?>>())
        {
            if (game.GetValueOrDefault("GAME") is Dictionary<string, object?> info && info.GetValueOrDefault("GID") is long id && id != gameId) continue;
            return game.GetValueOrDefault("PROS") is List<object?> roster ? ReadRoster(roster) : Array.Empty<BlazePlayer>();
        }
        return Array.Empty<BlazePlayer>();
    }

    internal static IReadOnlyList<BlazePlayer> ReadRoster(List<object?> roster)
    {
        var players = new List<BlazePlayer>(roster.Count);
        foreach (var entry in roster.OfType<Dictionary<string, object?>>())
        {
            if (entry.GetValueOrDefault("NAME") is not string name || name.Length == 0) continue;
            var state = entry.GetValueOrDefault("STAT") is long s && Enum.IsDefined(typeof(BlazePlayerState), (int)s) ? (BlazePlayerState)(int)s : BlazePlayerState.Reserved;
            var attributes = entry.GetValueOrDefault("PATT") as Dictionary<object, object?>;
            var team = state is BlazePlayerState.Playing or BlazePlayerState.Migrating or BlazePlayerState.Leaving
                && entry.GetValueOrDefault("TIDX") is long t and >= 0 and < 2 ? (int)t + 1 : 0;
            players.Add(new BlazePlayer(name, entry.GetValueOrDefault("PID") as long? ?? 0, team,
                Number(attributes, "rank") ?? 0, Number(attributes, "latency") is > 0 and < 9999 and var ms ? ms : null, state)
            {
                JoinedAt = entry.GetValueOrDefault("TIME") is long micros && micros > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(micros / 1000) : null,
                Premium = attributes?.GetValueOrDefault("premium") is string premium && premium.Equals("true", StringComparison.OrdinalIgnoreCase),
            });
        }
        return players;
    }

    private static int? Number(Dictionary<object, object?>? attributes, string key) =>
        attributes?.GetValueOrDefault(key) is string text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    internal static (string Host, int Port)? ReadInstance(string xml)
    {
        XElement root;
        try { root = XElement.Parse(xml); }
        catch (System.Xml.XmlException) { return null; }
        if (root.Name.LocalName != "serverinstanceinfo") return null;
        var value = root.Descendants("valu").FirstOrDefault();
        var host = (string?)value?.Element("hostname");
        if (string.IsNullOrEmpty(host) || !host.EndsWith(".ea.com", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse((string?)value?.Element("port"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536
            ? (host, port) : null;
    }

    internal static bool IsBlazeServer(X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        if (certificate is null || (errors & (SslPolicyErrors.RemoteCertificateNotAvailable | SslPolicyErrors.RemoteCertificateNameMismatch)) != 0) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(Authority.Value);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (presented is not null)
            foreach (var element in presented.ChainElements) chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        using var leaf = new X509Certificate2(certificate);
        return chain.Build(leaf);
    }

    private static bool IsRedirector(X509Certificate? certificate) =>
        certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())), RedirectorThumbprint, StringComparison.Ordinal);

    private async Task<(string Host, int Port)> LookUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            var request = new XElement("serverinstancerequest",
                new XElement("name", ServiceName),
                new XElement("environment", "prod"),
                new XElement("platform", "Windows"),
                new XElement("connectionprofile", "standardSecure_v4"),
                new XElement("clientname", "Snow"),
                new XElement("clientversion", "1"),
                new XElement("clientskuid", "pc"),
                new XElement("clientlocale", 0x656e5553),
                new XElement("clienttype", "CLIENT_TYPE_GAMEPLAY_USER"));
            using var content = new StringContent(request.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml");
            using var response = await _redirector.PostAsync(Redirector, content, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ReadInstance(text) ?? throw new BlazeException("EA's redirector named no Battlefield 1 server.");
        }
        catch (HttpRequestException ex)
        {
            throw new BlazeException($"EA's redirector didn't answer ({ex.Message})", ex);
        }
    }
}

internal sealed class BlazeConnection : IAsyncDisposable
{
    private const int HeaderSize = 16;
    private readonly TcpClient _tcp;
    private readonly SslStream _ssl;
    private int _message;

    public bool Broken { get; private set; }

    private BlazeConnection(TcpClient tcp, SslStream ssl)
    {
        _tcp = tcp;
        _ssl = ssl;
    }

    public static async Task<BlazeConnection> OpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, certificate, chain, errors) => Bf1Blaze.IsBlazeServer(certificate, chain, errors),
            };
            if (!OperatingSystem.IsWindows()) options.CipherSuitesPolicy = Ciphers();
            try { await ssl.AuthenticateAsClientAsync(options, cancellationToken).ConfigureAwait(false); }
            catch
            {
                await ssl.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            return new BlazeConnection(tcp, ssl);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static CipherSuitesPolicy Ciphers() => new([
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_RSA_WITH_AES_128_GCM_SHA256,
    ]);

    public async Task<Dictionary<string, object?>> CallAsync(ushort component, ushort command, byte[] body, CancellationToken cancellationToken)
    {
        var number = ++_message & 0xffffff;
        var frame = new byte[HeaderSize + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(6), component);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(8), command);
        frame[10] = (byte)(number >> 16);
        frame[11] = (byte)(number >> 8);
        frame[12] = (byte)number;
        body.CopyTo(frame, HeaderSize);
        Broken = true;
        await _ssl.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var header = await ReadAsync(HeaderSize, cancellationToken).ConfigureAwait(false);
            var length = (long)BinaryPrimitives.ReadUInt32BigEndian(header) + BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
            if (length > 16 * 1024 * 1024) throw new BlazeException("Battlefield 1's server sent an oversized reply.");
            var payload = await ReadAsync((int)length, cancellationToken).ConfigureAwait(false);
            var type = header[13] >> 5;
            var reply = (header[10] << 16) | (header[11] << 8) | header[12];
            if (type == 2 || reply != number) continue;
            Broken = false;
            Dictionary<string, object?> fields;
            try { fields = Heat2Reader.Read(payload); }
            catch (FormatException ex) { throw new BlazeException($"Battlefield 1's server sent a reply Snow can't read ({ex.Message})", ex); }
            var error = fields.GetValueOrDefault("ERRC") as long? ?? 0;
            if (type == 3 || error != 0)
                throw new BlazeException($"Battlefield 1's server refused request {component}/{command} (error 0x{error:x8})", error);
            return fields;
        }
    }

    private async Task<byte[]> ReadAsync(int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        await _ssl.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer;
    }

    public async ValueTask DisposeAsync()
    {
        await _ssl.DisposeAsync().ConfigureAwait(false);
        _tcp.Dispose();
    }
}
