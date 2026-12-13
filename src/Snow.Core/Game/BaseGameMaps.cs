using Snow.Core.Platform;

namespace Snow.Core.Game;

public static class BaseGameMaps
{
    private const string Levels = "Data/Win32/Levels";

    public static bool Has(string gameDir, string map) =>
        map.Length > 0 && map.IndexOfAny(['/', '\\', ':']) < 0 && map != ".." &&
        HasFiles(map, file => File.Exists(HostPath.Combine(gameDir, file)));

    public static IReadOnlySet<int> Packs(string gameDir)
    {
        var levels = HostPath.Combine(gameDir, Levels);
        try
        {
            return Directory.Exists(levels)
                ? PacksOf(Directory.EnumerateDirectories(levels).Select(folder => Path.GetFileName(folder)), file => File.Exists(HostPath.Combine(gameDir, file)))
                : new HashSet<int>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new HashSet<int>(); }
    }

    public static IReadOnlySet<int> PacksIn(IEnumerable<string> files)
    {
        var names = files.Select(f => f.Replace('\\', '/')).Where(f => f.StartsWith(Levels + "/", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return PacksOf(names.Select(f => f.Split('/')[3]).Distinct(StringComparer.OrdinalIgnoreCase), names.Contains);
    }

    private static HashSet<int> PacksOf(IEnumerable<string> maps, Func<string, bool> exists) =>
        maps.Where(map => MapNames.PackOf(map) is not null && HasFiles(map, exists)).Select(MapNames.PackOf).OfType<int>().ToHashSet();

    private static bool HasFiles(string map, Func<string, bool> exists) =>
        exists($"{Levels}/{map}/{map}.toc") && exists($"{Levels}/{map}/{map}.sb");

    public static int? PackOfFile(string checkFile)
    {
        var path = checkFile.Replace('/', '\\');
        const string prefix = "Update\\Xpack";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var end = path.IndexOf('\\', prefix.Length);
        return end > prefix.Length && int.TryParse(path[prefix.Length..end], out var pack) ? pack : null;
    }
}
