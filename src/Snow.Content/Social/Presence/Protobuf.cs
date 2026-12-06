using System.Text;

namespace Snow.Content.Social.Presence;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "Only owns a MemoryStream, whose Dispose frees nothing.")]
internal sealed class ProtoWriter
{
    private readonly MemoryStream _buffer = new();

    public ProtoWriter String(int field, string? value)
    {
        if (string.IsNullOrEmpty(value)) return this;
        return Bytes(field, Encoding.UTF8.GetBytes(value));
    }

    public ProtoWriter Varint(int field, long value)
    {
        if (value == 0) return this;
        Tag(field, 0);
        WriteVarint((ulong)value);
        return this;
    }

    public ProtoWriter Bool(int field, bool value) => Varint(field, value ? 1 : 0);

    public ProtoWriter Integer(int field, long value)
    {
        Tag(field, 0);
        WriteVarint((ulong)value);
        return this;
    }

    public ProtoWriter Message(int field, byte[] message) => Bytes(field, message);

    public ProtoWriter Message(int field, Action<ProtoWriter> build)
    {
        var inner = new ProtoWriter();
        build(inner);
        return Bytes(field, inner.ToArray());
    }

    public byte[] ToArray() => _buffer.ToArray();

    private ProtoWriter Bytes(int field, byte[] bytes)
    {
        Tag(field, 2);
        WriteVarint((ulong)bytes.Length);
        _buffer.Write(bytes);
        return this;
    }

    private void Tag(int field, int wireType) => WriteVarint((ulong)((field << 3) | wireType));

    private void WriteVarint(ulong value)
    {
        while (value >= 0x80)
        {
            _buffer.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        _buffer.WriteByte((byte)value);
    }
}

internal readonly record struct ProtoField(int Number, ulong Varint, ReadOnlyMemory<byte> Payload)
{
    public string AsString() => Encoding.UTF8.GetString(Payload.Span);
}

internal static class ProtoReader
{
    public static IEnumerable<ProtoField> Fields(ReadOnlyMemory<byte> message)
    {
        var position = 0;
        while (position < message.Length)
        {
            var tag = ReadVarint(message.Span, ref position);
            var number = (int)(tag >> 3);
            switch ((int)(tag & 7))
            {
                case 0:
                    yield return new ProtoField(number, ReadVarint(message.Span, ref position), default);
                    break;
                case 2:
                    var length = ReadVarint(message.Span, ref position);
                    EnsureAvailable(message.Length, position, length);
                    yield return new ProtoField(number, 0, message.Slice(position, (int)length));
                    position += (int)length;
                    break;
                case 1:
                    EnsureAvailable(message.Length, position, 8);
                    position += 8;
                    break;
                case 5:
                    EnsureAvailable(message.Length, position, 4);
                    position += 4;
                    break;
                default: throw new InvalidDataException($"Unsupported protobuf wire type {tag & 7}.");
            }
        }
    }

    private static void EnsureAvailable(int messageLength, int position, ulong length)
    {
        if (length > (ulong)(messageLength - position)) throw new InvalidDataException("Truncated protobuf field.");
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int position)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            if (position >= data.Length) throw new InvalidDataException("Truncated protobuf varint.");
            var b = data[position++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("Protobuf varint too long.");
    }
}
