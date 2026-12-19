using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Snow.Core.Net;

namespace Snow.Content.Download;

public sealed class RemoteZipArchive
{
    private const uint EocdSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EocdSignature = 0x06064b50;
    private const uint CentralHeaderSignature = 0x02014b50;

    private static readonly Encoding LegacyNames = LegacyNameEncoding();

    private static Encoding LegacyNameEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(437);
    }

    private readonly HttpClient _http;
    private readonly string _url;

    public RemoteZipArchive(string url, HttpClient? http = null)
    {
        _url = url;
        _http = http ?? SnowHttp.Create();
    }

    public long TotalSize { get; private set; }

    public async Task<IReadOnlyList<ZipEntry>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        var total = await GetTotalSizeAsync(cancellationToken).ConfigureAwait(false);
        TotalSize = total;

        var tailLen = (int)Math.Min(total, 22 + 65535 + 20 + 56);
        var tailStart = total - tailLen;
        var tail = await GetRangeAsync(tailStart, total - 1, cancellationToken).ConfigureAwait(false);

        var eocd = FindEocd(tail);
        if (eocd < 0) throw new InvalidDataException("ZIP end-of-central-directory record not found.");

        long cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocd + 16));
        long cdSize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocd + 12));
        long cdCount = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(eocd + 10));

        if (cdOffset == 0xFFFFFFFF || cdSize == 0xFFFFFFFF || cdCount == 0xFFFF)
        {
            (cdOffset, cdSize, cdCount) =
                await ReadZip64EocdAsync(tail, tailStart, eocd, cancellationToken).ConfigureAwait(false);
        }

        byte[] cd;
        if (cdOffset >= tailStart)
            cd = tail[(int)(cdOffset - tailStart)..(int)(cdOffset - tailStart + cdSize)];
        else
            cd = await GetRangeAsync(cdOffset, cdOffset + cdSize - 1, cancellationToken).ConfigureAwait(false);

        return ParseCentralDirectory(cd, cdCount);
    }

    private static int FindEocd(byte[] tail)
    {
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) == EocdSignature) return i;
        }
        return -1;
    }

    private async Task<(long Offset, long Size, long Count)> ReadZip64EocdAsync(
        byte[] tail, long tailStart, int eocd, CancellationToken cancellationToken)
    {
        var locPos = eocd - 20;
        if (locPos < 0 || BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(locPos)) != Zip64LocatorSignature)
            throw new InvalidDataException("ZIP64 locator not found where expected.");

        long z64Offset = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(locPos + 8));

        byte[] rec;
        int at;
        if (z64Offset >= tailStart) { rec = tail; at = (int)(z64Offset - tailStart); }
        else { rec = await GetRangeAsync(z64Offset, z64Offset + 55, cancellationToken).ConfigureAwait(false); at = 0; }

        if (BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(at)) != Zip64EocdSignature)
            throw new InvalidDataException("ZIP64 end-of-central-directory record not found.");

        var count = BinaryPrimitives.ReadInt64LittleEndian(rec.AsSpan(at + 32));
        var size = BinaryPrimitives.ReadInt64LittleEndian(rec.AsSpan(at + 40));
        var offset = BinaryPrimitives.ReadInt64LittleEndian(rec.AsSpan(at + 48));
        return (offset, size, count);
    }

    private static List<ZipEntry> ParseCentralDirectory(byte[] cd, long expectedCount)
    {
        var entries = new List<ZipEntry>(expectedCount > 0 && expectedCount < int.MaxValue ? (int)expectedCount : 16);
        var pos = 0;
        while (pos + 46 <= cd.Length &&
               BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos)) == CentralHeaderSignature)
        {
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(pos + 8));
            var method = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(pos + 10));
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos + 16));
            long compSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos + 20));
            long uncompSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos + 24));
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(pos + 28));
            var extraLen = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(pos + 30));
            var commentLen = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(pos + 32));
            long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos + 42));

            var nameBytes = cd.AsSpan(pos + 46, nameLen);
            var name = (flags & 0x800) != 0
                ? Encoding.UTF8.GetString(nameBytes)
                : LegacyNames.GetString(nameBytes);

            if (uncompSize == 0xFFFFFFFF || compSize == 0xFFFFFFFF || localOffset == 0xFFFFFFFF)
            {
                (uncompSize, compSize, localOffset) = ApplyZip64Extra(
                    cd.AsSpan(pos + 46 + nameLen, extraLen), uncompSize, compSize, localOffset);
            }

            entries.Add(new ZipEntry(name, crc, method, compSize, uncompSize, localOffset));
            pos += 46 + nameLen + extraLen + commentLen;
        }
        return entries;
    }

    private static (long Uncomp, long Comp, long Offset) ApplyZip64Extra(
        ReadOnlySpan<byte> extra, long uncomp, long comp, long offset)
    {
        var p = 0;
        while (p + 4 <= extra.Length)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(extra[p..]);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(p + 2)..]);
            var data = p + 4;
            if (id == 0x0001)
            {
                var q = data;
                if (uncomp == 0xFFFFFFFF) { uncomp = BinaryPrimitives.ReadInt64LittleEndian(extra[q..]); q += 8; }
                if (comp == 0xFFFFFFFF) { comp = BinaryPrimitives.ReadInt64LittleEndian(extra[q..]); q += 8; }
                if (offset == 0xFFFFFFFF) { offset = BinaryPrimitives.ReadInt64LittleEndian(extra[q..]); }
                break;
            }
            p = data + size;
        }
        return (uncomp, comp, offset);
    }

    private Task<long> GetTotalSizeAsync(CancellationToken cancellationToken) =>
        HttpRetry.RunAsync(async token =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _url);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = await _http.SendAsync(request, token).ConfigureAwait(false);

            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                throw new IOException($"Range probe returned {(int)response.StatusCode}, expected 206.");
            }
            if (response.Content.Headers.ContentRange?.Length is null)
            {
                throw new InvalidDataException("Server did not report a total size for ranged requests.");
            }
            return response.Content.Headers.ContentRange.Length.Value;
        }, cancellationToken);

    private Task<byte[]> GetRangeAsync(long from, long to, CancellationToken cancellationToken) =>
        GetRangeAsync(_http, _url, from, to, cancellationToken);

    internal static Task<byte[]> GetRangeAsync(HttpClient http, string url, long from, long to, CancellationToken cancellationToken) =>
        HttpRetry.RunAsync(async token =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(from, to);
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                throw new IOException($"Expected 206 Partial Content, got {(int)response.StatusCode}.");
            }
            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }, cancellationToken);
}

public sealed record ZipEntry(
    string Name, uint Crc32, ushort Method, long CompressedSize, long UncompressedSize, long LocalHeaderOffset)
{
    public const ushort MethodStored = 0;
    public const ushort MethodDeflate = 8;

    public bool IsDirectory => Name.EndsWith('/') || Name.EndsWith('\\');
}
