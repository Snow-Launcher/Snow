using Snow.Content.Download;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public static class DroppedFiles
{
    public static List<string> Find(IEnumerable<ZipEntry>? previous, IReadOnlyCollection<ZipEntry> next, InstallerManifest? manifest,
        IEnumerable<string> onDisk)
    {
        var kept = next.Select(e => Key(e.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dropped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (previous ?? []).Where(e => !e.IsDirectory).Select(e => e.Name)
                     .Concat(manifest is { DeleteWhenPatching.Count: > 0 } ? onDisk.Where(manifest.IsDeletedWhenPatching) : []))
        {
            var key = Key(name);
            if (kept.Contains(key) || !seen.Add(key) || manifest?.IsKeptWhenPatching(key) == true) continue;
            dropped.Add(key);
        }
        return dropped;
    }

    public static IEnumerable<string> OnDisk(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => Key(Path.GetRelativePath(dir, f))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static int Remove(string dir, IReadOnlyList<string> dropped, IReporter reporter)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        var removed = 0;
        var emptied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in dropped)
        {
            var path = Path.GetFullPath(HostPath.Combine(dir, name));
            if (!path.StartsWith(root, StringComparison.Ordinal) || !File.Exists(path)) continue;
            try
            {
                File.Delete(path);
                removed++;
                if (Path.GetDirectoryName(path) is { } parent) emptied.Add(parent);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                reporter.Warn($"Couldn't remove {name}: {ex.Message}");
            }
        }
        foreach (var folder in emptied.OrderByDescending(f => f.Length)) RemoveEmpty(folder, root);
        return removed;
    }

    private static void RemoveEmpty(string folder, string root)
    {
        for (var current = folder; current.Length > root.Length && current.StartsWith(root, StringComparison.Ordinal);
             current = Path.GetDirectoryName(current) ?? root)
        {
            try
            {
                if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any()) return;
                Directory.Delete(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }

    private static string Key(string name) => ManifestPathPattern.Normalize(name);
}
