using System.Text;

namespace Snow.Core.Platform;

public sealed record SteamShortcut(string Name, string Exe, string StartDir, string LaunchOptions, string? Icon)
{
    public string QuotedExe => Quote(Exe);

    public uint AppId => SteamShortcuts.AppId(QuotedExe, Name);

    private static string Quote(string path) => path.StartsWith('"') ? path : $"\"{path}\"";

    internal VdfMap ToVdf() =>
    [
        new("appid", unchecked((int)AppId)),
        new("AppName", Name),
        new("Exe", QuotedExe),
        new("StartDir", Quote(StartDir)),
        new("icon", Icon ?? ""),
        new("ShortcutPath", ""),
        new("LaunchOptions", LaunchOptions),
        new("IsHidden", 0),
        new("AllowDesktopConfig", 1),
        new("AllowOverlay", 1),
        new("OpenVR", 0),
        new("Devkit", 0),
        new("DevkitGameID", ""),
        new("DevkitOverrideAppID", 0),
        new("LastPlayTime", 0),
        new("FlatpakAppID", ""),
        new("tags", new VdfMap()),
    ];
}

public static class SteamShortcuts
{
    public static uint AppId(string quotedExe, string name) => Crc32(Encoding.UTF8.GetBytes(quotedExe + name)) | 0x80000000;

    public static VdfMap Empty() => [new("shortcuts", new VdfMap())];

    public static bool Contains(VdfMap root, uint appId) => Entries(root).Any(e => IdOf(e) == appId);

    public static VdfMap Upsert(VdfMap root, SteamShortcut shortcut)
    {
        var list = List(root);
        var entry = shortcut.ToVdf();
        var index = list.FindIndex(p => p.Value is VdfMap e && IdOf(e) == shortcut.AppId);
        if (index >= 0) list[index] = new(list[index].Key, entry);
        else list.Add(new(list.Count.ToString(CultureInfo.InvariantCulture), entry));
        return root;
    }

    public static bool Remove(VdfMap root, uint appId)
    {
        var list = List(root);
        var removed = list.RemoveAll(p => p.Value is VdfMap e && IdOf(e) == appId) > 0;
        for (var i = 0; i < list.Count; i++) list[i] = new(i.ToString(CultureInfo.InvariantCulture), list[i].Value);
        return removed;
    }

    private static VdfMap List(VdfMap root)
    {
        if (root.Get("shortcuts") is VdfMap list) return list;
        list = [];
        root.Set("shortcuts", list);
        return list;
    }

    private static IEnumerable<VdfMap> Entries(VdfMap root) => List(root).Select(p => p.Value).OfType<VdfMap>();

    private static uint? IdOf(VdfMap entry) =>
        entry.Get("appid") is int id ? unchecked((uint)id)
        : entry.Get("AppName") is string name && entry.Get("Exe") is string exe ? AppId(exe, name)
        : null;

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
