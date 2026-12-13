using Snow.Core.Platform;

namespace Snow.Core.Game;

public static class BaseGameMaps
{
    private const string Levels = "Data/Win32/Levels";

    public static bool Has(string gameDir, string map) =>
        map.Length > 0 && map.IndexOfAny(['/', '\\', ':']) < 0 && map != ".." &&
        File.Exists(HostPath.Combine(gameDir, $"{Levels}/{map}/{map}.toc")) &&
        File.Exists(HostPath.Combine(gameDir, $"{Levels}/{map}/{map}.sb"));

    public static IReadOnlySet<int> Packs(string gameDir)
    {
        var packs = new HashSet<int>();
        var levels = HostPath.Combine(gameDir, Levels);
        try
        {
            if (!Directory.Exists(levels)) return packs;
            foreach (var folder in Directory.EnumerateDirectories(levels))
                if (Path.GetFileName(folder) is var map && MapNames.PackOf(map) is { } pack && !packs.Contains(pack) && Has(gameDir, map)) packs.Add(pack);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return packs;
    }

    public static IReadOnlySet<int> PacksIn(IEnumerable<string> files)
    {
        var names = files.Select(f => f.Replace('\\', '/')).Where(f => f.StartsWith(Levels + "/", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Select(f => f.Split('/')[3]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(map => names.Contains($"{Levels}/{map}/{map}.toc") && names.Contains($"{Levels}/{map}/{map}.sb"))
            .Select(MapNames.PackOf).OfType<int>().ToHashSet();
    }

    public static int? PackOfFile(string checkFile)
    {
        var path = checkFile.Replace('/', '\\');
        const string prefix = "Update\\Xpack";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var end = path.IndexOf('\\', prefix.Length);
        return end > prefix.Length && int.TryParse(path[prefix.Length..end], out var pack) ? pack : null;
    }
}
