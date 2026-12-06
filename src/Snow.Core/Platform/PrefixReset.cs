using System.Globalization;

namespace Snow.Core.Platform;

public static class PrefixReset
{
    public static string? Problem(string prefix, IEnumerable<(string Name, string Dir)> games, IEnumerable<int> runningIn)
    {
        if (!Directory.Exists(prefix)) return $"There's no prefix at {prefix} yet; Snow creates it when a game needs it.";
        if (IsInside(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), prefix) || !Path.IsPathRooted(prefix))
            return $"{prefix} isn't a prefix Snow can reset.";
        var inside = games.Where(g => IsInside(g.Dir, prefix)).Select(g => g.Name).ToList();
        if (inside.Count > 0)
            return $"{string.Join(", ", inside)} {(inside.Count == 1 ? "is" : "are")} installed inside this prefix, so resetting it would remove {(inside.Count == 1 ? "it" : "them")}. Move {(inside.Count == 1 ? "it" : "them")} first (snow move).";
        var running = runningIn.ToList();
        if (running.Count > 0)
            return $"{running.Count} program(s) still run in this prefix (process {string.Join(", ", running.Take(5))}). Close them first.";
        return null;
    }

    public static string BackupPath(string prefix, DateTime now)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(prefix);
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = $"{trimmed}-old-{stamp}";
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = $"{trimmed}-old-{stamp}-{i}";
        return path;
    }

    public static string MoveAside(string prefix, DateTime now)
    {
        var backup = BackupPath(prefix, now);
        Directory.Move(Path.TrimEndingDirectorySeparator(prefix), backup);
        return backup;
    }

    public static IReadOnlyList<int> ProcessesUsing(string prefix)
    {
        if (!OperatingSystem.IsLinux()) return [];
        var found = new List<int>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) continue;
            string environ;
            try { environ = File.ReadAllText(Path.Combine(dir, "environ")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (UsesPrefix(environ.Split('\0'), prefix)) found.Add(pid);
        }
        return found;
    }

    public static bool UsesPrefix(IEnumerable<string> environment, string prefix)
    {
        foreach (var entry in environment)
        {
            var eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            var name = entry[..eq];
            var value = entry[(eq + 1)..];
            if (name == "WINEPREFIX" && SamePath(value, prefix)) return true;
            if (name == "STEAM_COMPAT_DATA_PATH" && (SamePath(value, prefix) || SamePath(Path.Combine(value, "pfx"), prefix))) return true;
        }
        return false;
    }

    private static bool SamePath(string a, string b) =>
        a.Length > 0 && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.Ordinal);

    private static bool IsInside(string path, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return p == f || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
