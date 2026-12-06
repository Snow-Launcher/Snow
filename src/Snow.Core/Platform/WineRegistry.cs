using System.Text;

namespace Snow.Core.Platform;

public static class WineRegistry
{
    public static string? GetMachineString(string keyPath, string valueName) =>
        GetMachineString(Path.Combine(Wine.Prefix, "system.reg"), keyPath, valueName);

    public static string? GetMachineString(string systemRegPath, string keyPath, string valueName)
    {
        if (!File.Exists(systemRegPath)) return null;
        var candidates = Views(keyPath.Trim('\\')).ToList();
        string? found = null;
        string? currentKey = null;
        try
        {
            foreach (var line in File.ReadLines(systemRegPath, Encoding.UTF8))
            {
                if (line.StartsWith('['))
                {
                    var close = line.LastIndexOf(']');
                    currentKey = close > 0 ? Unescape(line[1..close]) : null;
                    continue;
                }
                if (currentKey is null || !line.StartsWith('"')) continue;
                var matchIndex = candidates.FindIndex(c => c.Equals(currentKey, StringComparison.OrdinalIgnoreCase));
                if (matchIndex < 0) continue;

                if (TryParseString(line, out var name, out var value)
                    && name.Equals(valueName, StringComparison.OrdinalIgnoreCase))
                {
                    if (matchIndex == 0) return value;
                    found ??= value;
                }
            }
        }
        catch (IOException) { return null; }
        return found;
    }

    public static IReadOnlyList<(string Key, string? Value)> ExistingKeys(string keyPath, string valueName)
    {
        var path = Path.Combine(Wine.Prefix, "system.reg");
        var result = new List<(string Key, string? Value)>();
        if (!File.Exists(path)) return result;
        var candidates = Views(keyPath.Trim('\\')).ToList();
        string? currentKey = null;
        var index = -1;
        try
        {
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                if (line.StartsWith('['))
                {
                    var close = line.LastIndexOf(']');
                    currentKey = close > 0 ? Unescape(line[1..close]) : null;
                    var match = currentKey is null ? null : candidates.FirstOrDefault(c => c.Equals(currentKey, StringComparison.OrdinalIgnoreCase));
                    index = -1;
                    if (match is not null) { result.Add((match, null)); index = result.Count - 1; }
                    continue;
                }
                if (index >= 0 && line.StartsWith('"') && TryParseString(line, out var name, out var value)
                    && name.Equals(valueName, StringComparison.OrdinalIgnoreCase))
                    result[index] = (result[index].Key, value);
            }
        }
        catch (IOException) { }
        return result;
    }

    public static IReadOnlyList<(string Key, IReadOnlyDictionary<string, string> Values)> LiveSubKeys(string parentKey)
    {
        var parents = Views(parentKey.Trim('\\')).ToList();
        return LiveTree(parentKey).Where(k => k.Key.LastIndexOf('\\') is var cut && cut > 0 &&
            parents.Any(p => p.Equals(k.Key[..cut], StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public static IReadOnlyList<(string Key, IReadOnlyDictionary<string, string> Values)> LiveTree(string keyPath)
    {
        var result = new List<(string Key, IReadOnlyDictionary<string, string> Values)>();
        const string hklm = @"HKEY_LOCAL_MACHINE\";
        foreach (var view in Views(keyPath.Trim('\\')))
        {
            var file = Path.Combine(Path.GetTempPath(), "snow-reg-" + Guid.NewGuid().ToString("N") + ".reg");
            try
            {
                if (!Wine.RunTool("reg", new[] { "export", @"HKLM\" + view, Wine.ToWindowsPath(file), "/y", "/reg:64" }).Succeeded || !File.Exists(file))
                    continue;
                Dictionary<string, string>? current = null;
                foreach (var line in File.ReadLines(file))
                {
                    if (line.StartsWith('['))
                    {
                        var key = line.Trim().TrimStart('[').TrimEnd(']');
                        if (key.StartsWith(hklm, StringComparison.OrdinalIgnoreCase)) key = key[hklm.Length..];
                        current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        result.Add((key, current));
                        continue;
                    }
                    if (current is not null && line.StartsWith('"') && TryParseString(line, out var name, out var value)) current[name] = value;
                }
            }
            catch (IOException) { }
            finally
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }
        return result;
    }

    public static IReadOnlyList<(string Key, IReadOnlyDictionary<string, string> Values)> KeyTree(string keyPath)
    {
        var path = Path.Combine(Wine.Prefix, "system.reg");
        var result = new List<(string Key, IReadOnlyDictionary<string, string> Values)>();
        if (!File.Exists(path)) return result;
        var roots = Views(keyPath.Trim('\\')).ToList();
        Dictionary<string, string>? current = null;
        try
        {
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                if (line.StartsWith('['))
                {
                    var close = line.LastIndexOf(']');
                    var key = close > 0 ? Unescape(line[1..close]) : "";
                    current = roots.Any(r => key.Equals(r, StringComparison.OrdinalIgnoreCase) || key.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))
                        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
                    if (current is not null) result.Add((key, current));
                    continue;
                }
                if (current is not null && line.StartsWith('"') && TryParseString(line, out var name, out var value)) current[name] = value;
            }
        }
        catch (IOException) { }
        return result;
    }

    public static IReadOnlyList<(string Key, IReadOnlyDictionary<string, string> Values)> SubKeys(string parentKey)
    {
        var path = Path.Combine(Wine.Prefix, "system.reg");
        var result = new List<(string Key, IReadOnlyDictionary<string, string> Values)>();
        if (!File.Exists(path)) return result;
        var parents = Views(parentKey.Trim('\\')).Select(p => p + "\\").ToList();
        Dictionary<string, string>? current = null;
        try
        {
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                if (line.StartsWith('['))
                {
                    var close = line.LastIndexOf(']');
                    var key = close > 0 ? Unescape(line[1..close]) : "";
                    var parent = parents.FirstOrDefault(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                    current = parent is not null && !key[parent.Length..].Contains('\\')
                        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
                    if (current is not null) result.Add((key, current));
                    continue;
                }
                if (current is not null && line.StartsWith('"') && TryParseString(line, out var name, out var value)) current[name] = value;
            }
        }
        catch (IOException) { }
        return result;
    }

    private static IEnumerable<string> Views(string keyPath)
    {
        yield return keyPath;
        const string software = @"SOFTWARE\";
        if (keyPath.StartsWith(software, StringComparison.OrdinalIgnoreCase)
            && !keyPath.StartsWith(software + @"Wow6432Node\", StringComparison.OrdinalIgnoreCase))
        {
            yield return software + @"Wow6432Node\" + keyPath[software.Length..];
        }
    }

    internal static bool TryParseString(string line, out string name, out string value)
    {
        name = value = "";
        var nameEnd = ClosingQuote(line, 1);
        if (nameEnd < 0 || nameEnd + 1 >= line.Length || line[nameEnd + 1] != '=') return false;
        name = Unescape(line[1..nameEnd]);

        var rest = line[(nameEnd + 2)..];
        if (rest.StartsWith("str(2):", StringComparison.Ordinal) || rest.StartsWith("str(7):", StringComparison.Ordinal)) rest = rest[7..];
        if (!rest.StartsWith('"')) return false;
        var valueEnd = ClosingQuote(rest, 1);
        if (valueEnd < 0) return false;
        value = Unescape(rest[1..valueEnd]);
        return true;
    }

    private static int ClosingQuote(string s, int from)
    {
        for (var i = from; i < s.Length; i++)
        {
            if (s[i] == '\\') { i++; continue; }
            if (s[i] == '"') return i;
        }
        return -1;
    }

    private static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
            var c = s[++i];
            switch (c)
            {
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case '0': sb.Append('\0'); break;
                case 'x':
                    var hex = new string(s.Skip(i + 1).TakeWhile(Uri.IsHexDigit).Take(4).ToArray());
                    if (hex.Length > 0) { sb.Append((char)Convert.ToInt32(hex, 16)); i += hex.Length; }
                    else sb.Append('x');
                    break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
