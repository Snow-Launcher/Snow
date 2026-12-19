using System.Buffers.Binary;
using System.Text;

namespace Snow.Content.Servers;

internal sealed class Heat2Writer
{
    private readonly List<byte> _bytes = new();

    public Heat2Writer Int(string tag, long value)
    {
        Tag(tag, 0);
        VarInt(value);
        return this;
    }

    public Heat2Writer String(string tag, string value)
    {
        Tag(tag, 1);
        var bytes = Encoding.UTF8.GetBytes(value);
        VarInt(bytes.Length + 1);
        _bytes.AddRange(bytes);
        _bytes.Add(0);
        return this;
    }

    public Heat2Writer EmptyBlob(string tag)
    {
        Tag(tag, 2);
        VarInt(0);
        return this;
    }

    public Heat2Writer IntList(string tag, params long[] values)
    {
        Tag(tag, 4);
        _bytes.Add(0);
        VarInt(values.Length);
        foreach (var v in values) VarInt(v);
        return this;
    }

    public Heat2Writer Struct(string tag, Heat2Writer members)
    {
        Tag(tag, 3);
        _bytes.AddRange(members._bytes);
        _bytes.Add(0);
        return this;
    }

    public byte[] ToArray() => _bytes.ToArray();

    internal static byte[] EncodeTag(string tag)
    {
        uint v = 0;
        for (var i = 0; i < 4; i++)
        {
            var c = i < tag.Length ? tag[i] : '\0';
            v = (v << 6) | (c == '\0' ? 0u : (uint)(c - 0x20) & 0x3f);
        }
        return [(byte)(v >> 16), (byte)(v >> 8), (byte)v];
    }

    private void Tag(string tag, byte type)
    {
        _bytes.AddRange(EncodeTag(tag));
        _bytes.Add(type);
    }

    private void VarInt(long value)
    {
        var negative = value < 0;
        var rest = (ulong)(negative ? -value : value);
        var first = (byte)(rest & 0x3f);
        if (negative) first |= 0x40;
        rest >>= 6;
        if (rest > 0) first |= 0x80;
        _bytes.Add(first);
        while (rest > 0)
        {
            var b = (byte)(rest & 0x7f);
            rest >>= 7;
            if (rest > 0) b |= 0x80;
            _bytes.Add(b);
        }
    }
}

internal static class Heat2Reader
{
    public static Dictionary<string, object?> Read(ReadOnlySpan<byte> data)
    {
        var position = 0;
        return Struct(data, ref position, top: true);
    }

    internal static string DecodeTag(ReadOnlySpan<byte> data)
    {
        var v = (data[0] << 16) | (data[1] << 8) | data[2];
        var text = new StringBuilder(4);
        for (var i = 0; i < 4; i++)
        {
            var c = (v >> (18 - 6 * i)) & 0x3f;
            if (c != 0) text.Append((char)(c + 0x20));
        }
        return text.ToString();
    }

    private static Dictionary<string, object?> Struct(ReadOnlySpan<byte> data, ref int position, bool top)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!top && position < data.Length && data[position] == 2) position++;
        while (position < data.Length)
        {
            if (data[position] == 0)
            {
                position++;
                if (top) continue;
                return fields;
            }
            Need(data, position, 4);
            var tag = DecodeTag(data[position..]);
            var type = data[position + 3];
            position += 4;
            fields[tag] = Value(data, ref position, type);
        }
        if (!top) throw new FormatException("A Blaze structure ended early.");
        return fields;
    }

    private static object? Value(ReadOnlySpan<byte> data, ref int position, int type)
    {
        switch (type)
        {
            case 0:
            case 0xB:
                return VarInt(data, ref position);
            case 1:
            {
                var length = Length(data, ref position);
                Need(data, position, length);
                var text = Encoding.UTF8.GetString(data.Slice(position, Math.Max(0, length - 1)));
                position += length;
                return text;
            }
            case 2:
            {
                var length = Length(data, ref position);
                Need(data, position, length);
                var blob = data.Slice(position, length).ToArray();
                position += length;
                return blob;
            }
            case 3:
                return Struct(data, ref position, top: false);
            case 4:
            {
                Need(data, position, 1);
                var elementType = data[position++];
                var count = Length(data, ref position);
                var list = new List<object?>(Math.Min(count, 1024));
                for (var i = 0; i < count; i++) list.Add(Value(data, ref position, elementType));
                return list;
            }
            case 5:
            {
                Need(data, position, 2);
                var keyType = data[position];
                var valueType = data[position + 1];
                position += 2;
                var count = Length(data, ref position);
                var map = new Dictionary<object, object?>();
                for (var i = 0; i < count; i++)
                {
                    var key = Value(data, ref position, keyType) ?? "";
                    map[key] = Value(data, ref position, valueType);
                }
                return map;
            }
            case 6:
            {
                Need(data, position, 1);
                if (data[position++] == 0x7f) return null;
                Need(data, position, 4);
                var tag = DecodeTag(data[position..]);
                var memberType = data[position + 3];
                position += 4;
                return new Dictionary<string, object?>(StringComparer.Ordinal) { [tag] = Value(data, ref position, memberType) };
            }
            case 7:
            {
                var count = Length(data, ref position);
                var list = new List<object?>(Math.Min(count, 1024));
                for (var i = 0; i < count; i++) list.Add(VarInt(data, ref position));
                return list;
            }
            case 8:
                return new List<object?> { VarInt(data, ref position), VarInt(data, ref position) };
            case 9:
                return new List<object?> { VarInt(data, ref position), VarInt(data, ref position), VarInt(data, ref position) };
            case 0xA:
            {
                Need(data, position, 4);
                var value = BinaryPrimitives.ReadSingleBigEndian(data[position..]);
                position += 4;
                return value;
            }
            default:
                throw new FormatException($"Unknown Blaze field type {type}.");
        }
    }

    private static int Length(ReadOnlySpan<byte> data, ref int position)
    {
        var length = VarInt(data, ref position);
        if (length < 0 || length > data.Length) throw new FormatException("A Blaze length is out of range.");
        return (int)length;
    }

    private static long VarInt(ReadOnlySpan<byte> data, ref int position)
    {
        Need(data, position, 1);
        var b = data[position++];
        var negative = (b & 0x40) != 0;
        long value = b & 0x3f;
        var shift = 6;
        while ((b & 0x80) != 0)
        {
            Need(data, position, 1);
            b = data[position++];
            if (shift < 63) value |= (long)(b & 0x7f) << shift;
            shift += 7;
        }
        return negative ? -value : value;
    }

    private static void Need(ReadOnlySpan<byte> data, int position, int count)
    {
        if (position + count > data.Length) throw new FormatException("A Blaze reply ended early.");
    }
}
