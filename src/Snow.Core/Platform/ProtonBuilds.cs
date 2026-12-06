namespace Snow.Core.Platform;

public sealed record ProtonBuild(string Name, string Path);

public static class ProtonBuilds
{
    public static IReadOnlyList<string> Places(string home) =>
    [
        System.IO.Path.Combine(home, ".steam", "root", "compatibilitytools.d"),
        System.IO.Path.Combine(home, ".steam", "steam", "compatibilitytools.d"),
        System.IO.Path.Combine(home, ".local", "share", "Steam", "compatibilitytools.d"),
        System.IO.Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", "data", "Steam", "compatibilitytools.d"),
        System.IO.Path.Combine(home, ".local", "share", "umu", "compatibilitytools"),
        System.IO.Path.Combine(home, ".steam", "root", "steamapps", "common"),
        System.IO.Path.Combine(home, ".steam", "steam", "steamapps", "common"),
        System.IO.Path.Combine(home, ".local", "share", "Steam", "steamapps", "common"),
        "/usr/share/steam/compatibilitytools.d",
    ];

    public static IReadOnlyList<ProtonBuild> Find() =>
        Find(Places(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    public static IReadOnlyList<ProtonBuild> Find(IEnumerable<string> places)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<ProtonBuild>();
        foreach (var place in places)
        {
            IEnumerable<string> folders;
            try { folders = Directory.Exists(place) ? Directory.GetDirectories(place) : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var folder in folders)
            {
                if (!IsProton(folder)) continue;
                if (!seen.Add(RealPath(folder))) continue;
                found.Add(new ProtonBuild(System.IO.Path.GetFileName(folder), folder));
            }
        }
        return found.OrderByDescending(b => b.Name, NaturalOrder.Instance).ToList();
    }

    public static bool IsProton(string folder) => File.Exists(System.IO.Path.Combine(folder, "proton"));

    private static string RealPath(string path)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path);
            var resolved = System.IO.Path.GetPathRoot(full)!;
            foreach (var part in full[resolved.Length..].Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var next = System.IO.Path.Combine(resolved, part);
                var target = new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true);
                resolved = target is null ? next : System.IO.Path.GetFullPath(target.FullName);
            }
            return resolved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return path; }
    }

    private sealed class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x is null || y is null) return string.CompareOrdinal(x, y);
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
                {
                    var startX = i;
                    var startY = j;
                    while (i < x.Length && char.IsDigit(x[i])) i++;
                    while (j < y.Length && char.IsDigit(y[j])) j++;
                    var numberX = x[startX..i].TrimStart('0');
                    var numberY = y[startY..j].TrimStart('0');
                    var byNumber = numberX.Length != numberY.Length ? numberX.Length.CompareTo(numberY.Length) : string.CompareOrdinal(numberX, numberY);
                    if (byNumber != 0) return byNumber;
                    continue;
                }
                var byChar = char.ToLowerInvariant(x[i]).CompareTo(char.ToLowerInvariant(y[j]));
                if (byChar != 0) return byChar;
                i++;
                j++;
            }
            return (x.Length - i).CompareTo(y.Length - j);
        }
    }
}
