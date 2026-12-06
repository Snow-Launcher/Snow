namespace Snow.App;

public sealed class DownloadLedger
{
    private readonly object _gate = new();

    public DownloadLedger(string file) => FilePath = file;

    public string FilePath { get; }

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "jobs");

    public static DownloadLedger ForJob(string jobId) => new(Path.Combine(Folder, jobId + ".files"));

    public void Record(string root, IEnumerable<string> relativePaths)
    {
        var fullRoot = Path.GetFullPath(root);
        lock (_gate)
        {
            var known = Read();
            var fresh = relativePaths
                .Select(p => Path.GetFullPath(Path.Combine(fullRoot, p.Replace('\\', Path.DirectorySeparatorChar))))
                .Where(p => IsInside(fullRoot, p) && !known.Files.Contains(p) && !File.Exists(p))
                .Distinct()
                .ToList();
            if (fresh.Count == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllLines(FilePath, fresh.Select(p => fullRoot + "\t" + p));
        }
    }

    public long BytesOnDisk()
    {
        lock (_gate) return Read().Files.Sum(p => new FileInfo(p) is { Exists: true } f ? f.Length : 0);
    }

    public IReadOnlyList<string> DeleteFiles()
    {
        lock (_gate)
        {
            var (roots, files) = Read();
            var problems = new List<string>();
            foreach (var file in files)
            {
                try { File.Delete(file); }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add($"{file}: {ex.Message}"); }
            }
            foreach (var dir in files.Select(Path.GetDirectoryName).OfType<string>().Distinct().OrderByDescending(d => d.Length))
                RemoveEmptyUpTo(dir, roots);
            if (problems.Count == 0) Forget();
            return problems;
        }
    }

    public void Forget()
    {
        lock (_gate)
        {
            try { File.Delete(FilePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private (HashSet<string> Roots, HashSet<string> Files) Read()
    {
        var roots = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(FilePath)) return (roots, files);
        foreach (var line in File.ReadAllLines(FilePath))
        {
            var parts = line.Split('\t');
            if (parts.Length != 2) continue;
            roots.Add(parts[0]);
            files.Add(parts[1]);
        }
        return (roots, files);
    }

    private static void RemoveEmptyUpTo(string dir, HashSet<string> roots)
    {
        var current = dir;
        while (current is not null && !roots.Contains(current) && roots.Any(r => IsInside(r, current)))
        {
            try
            {
                if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any()) return;
                Directory.Delete(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            current = Path.GetDirectoryName(current);
        }
    }

    private static bool IsInside(string root, string path)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
