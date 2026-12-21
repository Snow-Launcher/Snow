using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Snow.Content.Servers;

internal interface IBlazeStream : IAsyncDisposable
{
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    Task<byte[]> ReadExactlyAsync(int count, CancellationToken cancellationToken);
}

internal interface IBlazeChannel : IAsyncDisposable
{
    Task<Dictionary<string, object?>> CallAsync(ushort component, ushort command, byte[] body, CancellationToken cancellationToken);

    Task<(ushort Component, ushort Command, Dictionary<string, object?> Body)> NextNotificationAsync(CancellationToken cancellationToken);
}

internal sealed class TlsBlazeStream : IBlazeStream
{
    private readonly TcpClient _tcp;
    private readonly SslStream _ssl;

    private TlsBlazeStream(TcpClient tcp, SslStream ssl)
    {
        _tcp = tcp;
        _ssl = ssl;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5397", Justification = "EA's redirectors send MD5-signed certificates, which SChannel refuses under TLS 1.2; see ADR 0151.")]
    internal static SslProtocols Md5SignedProtocols => OperatingSystem.IsWindows() ? (SslProtocols)0x3C0 : SslProtocols.Tls12;

    public static Task<TlsBlazeStream> OpenAsync(string host, int port, RemoteCertificateValidationCallback trust, CancellationToken cancellationToken) =>
        OpenAsync(host, port, trust, SslProtocols.Tls12, cancellationToken);

    public static async Task<TlsBlazeStream> OpenAsync(string host, int port, RemoteCertificateValidationCallback trust, SslProtocols protocols, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            try { await ssl.AuthenticateAsClientAsync(Options(host, trust, protocols), cancellationToken).ConfigureAwait(false); }
            catch
            {
                await ssl.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            return new TlsBlazeStream(tcp, ssl);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    public static RemoteCertificateValidationCallback Trusting(BlazeAuthority authority, string host) =>
        (_, certificate, _, _) => certificate is not null && authority.Trusts(certificate as X509Certificate2 ?? new X509Certificate2(certificate), host, DateTimeOffset.UtcNow);

    internal static SslClientAuthenticationOptions Options(string host, RemoteCertificateValidationCallback trust, SslProtocols protocols)
    {
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = protocols,
            RemoteCertificateValidationCallback = trust,
        };
        if (!OperatingSystem.IsWindows()) options.CipherSuitesPolicy = Ciphers();
        return options;
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static CipherSuitesPolicy Ciphers() => new([
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_RSA_WITH_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_RSA_WITH_AES_256_CBC_SHA,
        TlsCipherSuite.TLS_RSA_WITH_AES_128_CBC_SHA,
    ]);

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => _ssl.WriteAsync(data, cancellationToken).AsTask();

    public async Task<byte[]> ReadExactlyAsync(int count, CancellationToken cancellationToken)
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

internal sealed class Fire1Connection : IBlazeChannel
{
    public const int HeaderSize = 12;
    private readonly IBlazeStream _stream;
    private readonly string _server;
    private readonly Queue<(ushort Component, ushort Command, Dictionary<string, object?> Body)> _notifications = new();
    private ushort _message;

    internal Fire1Connection(IBlazeStream stream, string server)
    {
        _stream = stream;
        _server = server;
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
        await _stream.WriteAsync(Frame(component, command, number, body), cancellationToken).ConfigureAwait(false);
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
                throw new BlazeException($"{_server} refused request {component}/{command} (error 0x{header.Error:x4})", header.Error);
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
        var raw = await _stream.ReadExactlyAsync(HeaderSize, cancellationToken).ConfigureAwait(false);
        var header = Header.Read(raw);
        var length = header.Length;
        if (header.Extended) length += BinaryPrimitives.ReadUInt16BigEndian(await _stream.ReadExactlyAsync(2, cancellationToken).ConfigureAwait(false)) << 16;
        if (length > 16 * 1024 * 1024) throw new BlazeException($"{_server} sent an oversized reply.");
        var payload = await _stream.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
        try { return (header, Heat2Reader.Read(payload)); }
        catch (FormatException ex) { throw new BlazeException($"{_server} sent a reply Snow can't read ({ex.Message})", ex); }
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

    public ValueTask DisposeAsync() => _stream.DisposeAsync();
}

internal sealed class Fire2Connection : IBlazeChannel
{
    public const int HeaderSize = 16;
    private readonly IBlazeStream _stream;
    private readonly string _server;
    private readonly Queue<(ushort Component, ushort Command, Dictionary<string, object?> Body)> _notifications = new();
    private int _message;

    public bool Broken { get; private set; }

    internal Fire2Connection(IBlazeStream stream, string server)
    {
        _stream = stream;
        _server = server;
    }

    internal static byte[] Frame(ushort component, ushort command, int number, byte[] body)
    {
        var frame = new byte[HeaderSize + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(6), component);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(8), command);
        frame[10] = (byte)(number >> 16);
        frame[11] = (byte)(number >> 8);
        frame[12] = (byte)number;
        body.CopyTo(frame, HeaderSize);
        return frame;
    }

    public async Task<Dictionary<string, object?>> CallAsync(ushort component, ushort command, byte[] body, CancellationToken cancellationToken)
    {
        var number = ++_message & 0xffffff;
        Broken = true;
        await _stream.WriteAsync(Frame(component, command, number, body), cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var (header, payload) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (header.Kind == 2)
            {
                _notifications.Enqueue((header.Component, header.Command, Parse(payload)));
                continue;
            }
            if (header.Number != number) continue;
            Broken = false;
            var fields = Parse(payload);
            var error = fields.GetValueOrDefault("ERRC") as long? ?? 0;
            if (header.Kind == 3 || error != 0)
                throw new BlazeException($"{_server} refused request {component}/{command} (error 0x{error:x8})", error);
            return fields;
        }
    }

    public async Task<(ushort Component, ushort Command, Dictionary<string, object?> Body)> NextNotificationAsync(CancellationToken cancellationToken)
    {
        while (_notifications.Count == 0)
        {
            var (header, payload) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (header.Kind == 2) _notifications.Enqueue((header.Component, header.Command, Parse(payload)));
        }
        return _notifications.Dequeue();
    }

    private async Task<(Header Header, byte[] Payload)> ReadAsync(CancellationToken cancellationToken)
    {
        var header = Header.Read(await _stream.ReadExactlyAsync(HeaderSize, cancellationToken).ConfigureAwait(false));
        if (header.Length > 16 * 1024 * 1024) throw new BlazeException($"{_server} sent an oversized reply.");
        return (header, await _stream.ReadExactlyAsync((int)header.Length, cancellationToken).ConfigureAwait(false));
    }

    private Dictionary<string, object?> Parse(byte[] payload)
    {
        try { return Heat2Reader.Read(payload); }
        catch (FormatException ex) { throw new BlazeException($"{_server} sent a reply Snow can't read ({ex.Message})", ex); }
    }

    internal readonly record struct Header(long Length, ushort Component, ushort Command, int Number, int Kind)
    {
        public static Header Read(ReadOnlySpan<byte> raw) => new(
            (long)BinaryPrimitives.ReadUInt32BigEndian(raw) + BinaryPrimitives.ReadUInt16BigEndian(raw[4..]),
            BinaryPrimitives.ReadUInt16BigEndian(raw[6..]), BinaryPrimitives.ReadUInt16BigEndian(raw[8..]),
            (raw[10] << 16) | (raw[11] << 8) | raw[12], raw[13] >> 5);
    }

    public ValueTask DisposeAsync() => _stream.DisposeAsync();
}
