using System.Text;

namespace Snow.Core.Platform;

public sealed class VdfMap : List<KeyValuePair<string, object>>
{
    public object? Get(string key) => this.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    public void Set(string key, object value)
    {
        var index = FindIndex(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) this[index] = new(this[index].Key, value);
        else Add(new(key, value));
    }
}

public static class BinaryVdf
{
    private const byte Map = 0x00, Text = 0x01, Int = 0x02, Long = 0x07, End = 0x08;

    public static VdfMap Read(byte[] data)
    {
        var at = 0;
        var root = ReadMap(data, ref at);
        if (at != data.Length) throw new InvalidDataException($"Unexpected bytes after the end of the VDF data at {at}.");
        return root;
    }

    private static VdfMap ReadMap(byte[] data, ref int at)
    {
        var map = new VdfMap();
        while (true)
        {
            if (at >= data.Length) throw new InvalidDataException("The VDF data ends inside a map.");
            var type = data[at++];
            if (type == End) return map;
            var key = ReadText(data, ref at);
            object value = type switch
            {
                Map => ReadMap(data, ref at),
                Text => ReadText(data, ref at),
                Int => ReadInt(data, ref at),
                Long => ReadLong(data, ref at),
                _ => throw new InvalidDataException($"Unknown VDF value type 0x{type:x2} for '{key}'."),
            };
            map.Add(new(key, value));
        }
    }

    private static string ReadText(byte[] data, ref int at)
    {
        var end = Array.IndexOf(data, (byte)0, at);
        if (end < 0) throw new InvalidDataException("A VDF string has no end.");
        var text = Encoding.UTF8.GetString(data, at, end - at);
        at = end + 1;
        return text;
    }

    private static int ReadInt(byte[] data, ref int at)
    {
        if (at + 4 > data.Length) throw new InvalidDataException("A VDF number is cut off.");
        var value = BitConverter.ToInt32(data, at);
        at += 4;
        return value;
    }

    private static ulong ReadLong(byte[] data, ref int at)
    {
        if (at + 8 > data.Length) throw new InvalidDataException("A VDF number is cut off.");
        var value = BitConverter.ToUInt64(data, at);
        at += 8;
        return value;
    }

    public static byte[] Write(VdfMap root)
    {
        using var stream = new MemoryStream();
        WriteMap(stream, root);
        return stream.ToArray();
    }

    private static void WriteMap(Stream stream, VdfMap map)
    {
        foreach (var (key, value) in map)
        {
            switch (value)
            {
                case VdfMap child:
                    stream.WriteByte(Map); WriteText(stream, key); WriteMap(stream, child);
                    break;
                case string text:
                    stream.WriteByte(Text); WriteText(stream, key); WriteText(stream, text);
                    break;
                case int number:
                    stream.WriteByte(Int); WriteText(stream, key); stream.Write(BitConverter.GetBytes(number));
                    break;
                case ulong number:
                    stream.WriteByte(Long); WriteText(stream, key); stream.Write(BitConverter.GetBytes(number));
                    break;
                default:
                    throw new InvalidOperationException($"VDF can't hold a {value.GetType().Name} ('{key}').");
            }
        }
        stream.WriteByte(End);
    }

    private static void WriteText(Stream stream, string text)
    {
        stream.Write(Encoding.UTF8.GetBytes(text));
        stream.WriteByte(0);
    }
}
