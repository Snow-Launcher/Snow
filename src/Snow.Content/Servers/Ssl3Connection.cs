using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Snow.Content.Servers;

[SuppressMessage("Security", "CA5351", Justification = "EA's OTG3 certificates are MD5-signed and SSLv3 needs MD5; see ADR 0149.")]
[SuppressMessage("Security", "CA5350", Justification = "SSLv3's key derivation and Finished hash need SHA-1; see ADR 0149.")]
internal static class Otg3
{
    private const string Modulus =
        "knWhWwgCQLibQC/VnHHEUVhx2PAtk3/TDIscffkqBIbxkNExCsvY1BQSkDs1agZRSUzFde4KRimA8NU6Ubpdahk3M0NoJS3+35UmNnxDZPFWFw7xZ9VpVCD7OlWTXdSXvDrVj9JExZr/zQwx252UfKZmZvtLp174ZE4osaa4c5U=";

    private static readonly BigInteger N = new(Convert.FromBase64String(Modulus), isUnsigned: true, isBigEndian: true);
    private static readonly BigInteger E = 3;

    private static readonly (string Oid, byte[] Prefix, Func<byte[], byte[]> Hash)[] Algorithms =
    [
        ("1.2.840.113549.1.1.4", Convert.FromHexString("3020300c06082a864886f70d020505000410"), MD5.HashData),
        ("1.2.840.113549.1.1.5", Convert.FromHexString("3021300906052b0e03021a05000414"), SHA1.HashData),
        ("1.2.840.113549.1.1.11", Convert.FromHexString("3031300d060960864801650304020105000420"), SHA256.HashData),
    ];

    public static bool Trusts(X509Certificate2 certificate, string host, DateTimeOffset now) =>
        now >= certificate.NotBefore && now <= certificate.NotAfter && certificate.MatchesHostname(host, allowWildcards: true, allowCommonName: true)
        && IsSignedByOtg3(certificate.RawData);

    internal static bool IsSignedByOtg3(byte[] der)
    {
        try
        {
            var outer = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
            var signed = outer.ReadEncodedValue().ToArray();
            var oid = outer.ReadSequence().ReadObjectIdentifier();
            var signature = outer.ReadBitString(out _);
            if (Array.Find(Algorithms, a => a.Oid == oid) is not { Prefix: not null } algorithm) return false;
            var size = (int)((N.GetBitLength() + 7) / 8);
            if (signature.Length != size) return false;
            var block = BigInteger.ModPow(new BigInteger(signature, isUnsigned: true, isBigEndian: true), E, N).ToByteArray(isUnsigned: true, isBigEndian: true);
            var expected = new byte[size];
            var digest = algorithm.Hash(signed);
            var info = algorithm.Prefix.Length + digest.Length;
            expected[1] = 1;
            expected.AsSpan(2, size - info - 3).Fill(0xff);
            algorithm.Prefix.CopyTo(expected, size - info);
            digest.CopyTo(expected, size - digest.Length);
            var padded = new byte[size];
            block.CopyTo(padded, size - block.Length);
            return CryptographicOperations.FixedTimeEquals(padded, expected);
        }
        catch (AsnContentException)
        {
            return false;
        }
    }
}

[SuppressMessage("Security", "CA5351", Justification = "BF3's Blaze server speaks only SSLv3 with RC4-MD5; see ADR 0149.")]
[SuppressMessage("Security", "CA5350", Justification = "SSLv3's key derivation and Finished hash need SHA-1; see ADR 0149.")]
internal sealed class Ssl3Connection : IAsyncDisposable
{
    private const byte ChangeCipherSpec = 20;
    private const byte Alert = 21;
    private const byte Handshake = 22;
    private const byte ApplicationData = 23;
    private const int MaxFragment = 16384;
    private const int MacSize = 16;
    private static readonly byte[] Version = [3, 0];

    private readonly TcpClient _tcp;
    private NetworkStream _stream = null!;
    private readonly MemoryStream _transcript = new();
    private readonly List<byte> _handshakeBytes = new();
    private Rc4? _encrypt;
    private Rc4? _decrypt;
    private byte[] _writeMac = [];
    private byte[] _readMac = [];
    private ulong _writeSequence;
    private ulong _readSequence;
    private byte[] _plain = [];
    private int _plainOffset;

    private Ssl3Connection(TcpClient tcp)
    {
        _tcp = tcp;
    }

    public static async Task<Ssl3Connection> OpenAsync(string host, int port, Func<X509Certificate2, bool> trust, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient();
        var connection = new Ssl3Connection(tcp);
        try
        {
            await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            connection._stream = tcp.GetStream();
            await connection.HandshakeAsync(trust, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task HandshakeAsync(Func<X509Certificate2, bool> trust, CancellationToken cancellationToken)
    {
        var clientRandom = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(clientRandom, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        RandomNumberGenerator.Fill(clientRandom.AsSpan(4));
        await SendHandshakeAsync(1, [.. Version, .. clientRandom, 0, 0, 2, 0, 4, 1, 0], cancellationToken).ConfigureAwait(false);

        byte[]? serverRandom = null;
        X509Certificate2? certificate = null;
        try
        {
            while (true)
            {
                var (type, body) = await ReadHandshakeAsync(cancellationToken).ConfigureAwait(false);
                if (type == 2) serverRandom = ReadServerHello(body);
                else if (type == 11) certificate = ReadCertificate(body);
                else if (type == 14) break;
                else throw new AuthenticationException($"The server asked for an unsupported SSLv3 handshake step ({type}).");
            }
            if (serverRandom is null || certificate is null) throw new AuthenticationException("The server's SSLv3 handshake was incomplete.");
            if (!trust(certificate)) throw new AuthenticationException("The server's certificate isn't signed by EA's OTG3 authority.");

            var preMaster = new byte[48];
            Version.CopyTo(preMaster, 0);
            RandomNumberGenerator.Fill(preMaster.AsSpan(2));
            using (var key = certificate.GetRSAPublicKey() ?? throw new AuthenticationException("The server's certificate has no RSA key."))
            {
                await SendHandshakeAsync(16, key.Encrypt(preMaster, RSAEncryptionPadding.Pkcs1), cancellationToken).ConfigureAwait(false);
            }
            var master = Derive(preMaster, clientRandom, serverRandom, 48);
            var keys = Derive(master, serverRandom, clientRandom, 64);
            _writeMac = keys[..16];
            _readMac = keys[16..32];

            var clientFinished = Finished(master, "CLNT"u8);
            await WriteRecordAsync(ChangeCipherSpec, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            _encrypt = new Rc4(keys.AsSpan(32, 16));
            await SendHandshakeAsync(20, clientFinished, cancellationToken).ConfigureAwait(false);
            var serverFinished = Finished(master, "SRVR"u8);

            var (recordType, change) = await ReadRecordAsync(cancellationToken).ConfigureAwait(false);
            if (recordType != ChangeCipherSpec || change is not [1]) throw new AuthenticationException("The server didn't switch to encryption.");
            _decrypt = new Rc4(keys.AsSpan(48, 16));
            var (finishedType, finished) = await ReadHandshakeAsync(cancellationToken).ConfigureAwait(false);
            if (finishedType != 20 || !CryptographicOperations.FixedTimeEquals(finished, serverFinished))
                throw new AuthenticationException("The server's SSLv3 Finished message didn't match.");
        }
        finally
        {
            certificate?.Dispose();
        }
    }

    private static byte[] ReadServerHello(byte[] body)
    {
        if (body.Length < 38 || body[0] != 3 || body[1] != 0) throw new AuthenticationException("The server didn't answer with SSLv3.");
        var sessionLength = body[34];
        if (body.Length < 38 + sessionLength || body[35 + sessionLength] != 0 || body[36 + sessionLength] != 4 || body[37 + sessionLength] != 0)
            throw new AuthenticationException("The server chose a cipher other than RC4-MD5.");
        return body[2..34];
    }

    private static X509Certificate2 ReadCertificate(byte[] body)
    {
        if (body.Length < 6) throw new AuthenticationException("The server sent no certificate.");
        var length = (body[3] << 16) | (body[4] << 8) | body[5];
        if (body.Length < 6 + length) throw new AuthenticationException("The server's certificate was cut short.");
        return X509CertificateLoader.LoadCertificate(body.AsSpan(6, length));
    }

    internal static byte[] Derive(byte[] secret, byte[] first, byte[] second, int length)
    {
        var output = new byte[length];
        for (int i = 0, done = 0; done < length; i++)
        {
            var label = Enumerable.Repeat((byte)('A' + i), i + 1).ToArray();
            var block = MD5.HashData([.. secret, .. SHA1.HashData([.. label, .. secret, .. first, .. second])]);
            var count = Math.Min(block.Length, length - done);
            block.AsSpan(0, count).CopyTo(output.AsSpan(done));
            done += count;
        }
        return output;
    }

    private byte[] Finished(byte[] master, ReadOnlySpan<byte> sender) => Finished(master, _transcript.ToArray(), sender);

    internal static byte[] Finished(byte[] master, byte[] transcript, ReadOnlySpan<byte> sender)
    {
        var md5 = MD5.HashData([.. master, .. Pad(0x5c, 48), .. MD5.HashData([.. transcript, .. sender, .. master, .. Pad(0x36, 48)])]);
        var sha = SHA1.HashData([.. master, .. Pad(0x5c, 40), .. SHA1.HashData([.. transcript, .. sender, .. master, .. Pad(0x36, 40)])]);
        return [.. md5, .. sha];
    }

    private static byte[] Pad(byte value, int count) => Enumerable.Repeat(value, count).ToArray();

    internal static byte[] Mac(byte[] secret, ulong sequence, byte type, ReadOnlySpan<byte> data)
    {
        var header = new byte[11];
        BinaryPrimitives.WriteUInt64BigEndian(header, sequence);
        header[8] = type;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(9), (ushort)data.Length);
        var inner = MD5.HashData([.. secret, .. Pad(0x36, 48), .. header, .. data]);
        return MD5.HashData([.. secret, .. Pad(0x5c, 48), .. inner]);
    }

    private async Task SendHandshakeAsync(byte type, byte[] body, CancellationToken cancellationToken)
    {
        var message = new byte[4 + body.Length];
        message[0] = type;
        message[1] = (byte)(body.Length >> 16);
        message[2] = (byte)(body.Length >> 8);
        message[3] = (byte)body.Length;
        body.CopyTo(message, 4);
        _transcript.Write(message);
        await WriteRecordAsync(Handshake, message, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(byte Type, byte[] Body)> ReadHandshakeAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_handshakeBytes.Count >= 4)
            {
                var length = (_handshakeBytes[1] << 16) | (_handshakeBytes[2] << 8) | _handshakeBytes[3];
                if (_handshakeBytes.Count >= 4 + length)
                {
                    var message = _handshakeBytes.GetRange(0, 4 + length).ToArray();
                    _handshakeBytes.RemoveRange(0, 4 + length);
                    _transcript.Write(message);
                    return (message[0], message[4..]);
                }
            }
            var (type, data) = await ReadRecordAsync(cancellationToken).ConfigureAwait(false);
            if (type != Handshake) throw new AuthenticationException($"The server sent record type {type} during the handshake.");
            _handshakeBytes.AddRange(data);
        }
    }

    private async Task WriteRecordAsync(byte type, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var payload = data.ToArray();
        if (_encrypt is { } cipher)
        {
            payload = [.. payload, .. Mac(_writeMac, _writeSequence++, type, payload)];
            cipher.Apply(payload);
        }
        var record = new byte[5 + payload.Length];
        record[0] = type;
        Version.CopyTo(record, 1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(3), (ushort)payload.Length);
        payload.CopyTo(record, 5);
        await _stream.WriteAsync(record, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(byte Type, byte[] Data)> ReadRecordAsync(CancellationToken cancellationToken)
    {
        var header = new byte[5];
        await _stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3));
        if (length > MaxFragment + 2048) throw new IOException("The server sent an oversized SSLv3 record.");
        var data = new byte[length];
        await _stream.ReadExactlyAsync(data, cancellationToken).ConfigureAwait(false);
        if (_decrypt is { } cipher)
        {
            if (data.Length < MacSize) throw new IOException("The server sent a record without a MAC.");
            cipher.Apply(data);
            var body = data[..^MacSize];
            if (!CryptographicOperations.FixedTimeEquals(Mac(_readMac, _readSequence++, header[0], body), data.AsSpan(data.Length - MacSize)))
                throw new IOException("An SSLv3 record from the server failed its integrity check.");
            data = body;
        }
        if (header[0] == Alert) throw new IOException($"The server closed the connection (SSLv3 alert {Convert.ToHexString(data)}).");
        return (header[0], data);
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        for (var offset = 0; offset < data.Length; offset += MaxFragment)
            await WriteRecordAsync(ApplicationData, data.Slice(offset, Math.Min(MaxFragment, data.Length - offset)), cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> ReadExactlyAsync(int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        var filled = 0;
        while (filled < count)
        {
            if (_plainOffset >= _plain.Length)
            {
                var (type, data) = await ReadRecordAsync(cancellationToken).ConfigureAwait(false);
                if (type != ApplicationData) throw new IOException($"The server sent record type {type} instead of data.");
                _plain = data;
                _plainOffset = 0;
                continue;
            }
            var take = Math.Min(count - filled, _plain.Length - _plainOffset);
            _plain.AsSpan(_plainOffset, take).CopyTo(buffer.AsSpan(filled));
            _plainOffset += take;
            filled += take;
        }
        return buffer;
    }

    public ValueTask DisposeAsync()
    {
        _stream?.Dispose();
        _tcp.Dispose();
        _transcript.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed class Rc4
{
    private readonly byte[] _state = new byte[256];
    private int _i;
    private int _j;

    public Rc4(ReadOnlySpan<byte> key)
    {
        for (var k = 0; k < 256; k++) _state[k] = (byte)k;
        for (int k = 0, j = 0; k < 256; k++)
        {
            j = (j + _state[k] + key[k % key.Length]) & 0xff;
            (_state[k], _state[j]) = (_state[j], _state[k]);
        }
    }

    public void Apply(Span<byte> data)
    {
        for (var k = 0; k < data.Length; k++)
        {
            _i = (_i + 1) & 0xff;
            _j = (_j + _state[_i]) & 0xff;
            (_state[_i], _state[_j]) = (_state[_j], _state[_i]);
            data[k] ^= _state[(_state[_i] + _state[_j]) & 0xff];
        }
    }
}
