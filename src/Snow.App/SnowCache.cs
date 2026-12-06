namespace Snow.App;

public sealed record CacheCleared(int Files, long Bytes, IReadOnlyList<string> Problems);

public static class SnowCache
{
    private static readonly string[] Folders = ["catalog", "covers", "avatars", "dlcs", "maps", "ranks"];

    private static readonly string[] Files = ["library.json", "updates.json"];

    private static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow");

    public static long Size() =>
        Folders.Select(f => Path.Combine(Root, f)).Where(Directory.Exists)
            .SelectMany(d => SafeFiles(d)).Concat(Files.Select(f => Path.Combine(Root, f)).Where(File.Exists))
            .Sum(f => { try { return new FileInfo(f).Length; } catch (IOException) { return 0L; } });

    public static CacheCleared Clear()
    {
        var files = 0;
        var bytes = 0L;
        var problems = new List<string>();
        var targets = Folders.Select(f => Path.Combine(Root, f)).Where(Directory.Exists).SelectMany(d => SafeFiles(d))
            .Concat(Files.Select(f => Path.Combine(Root, f)).Where(File.Exists)).ToList();
        foreach (var file in targets)
        {
            try
            {
                var length = new FileInfo(file).Length;
                File.Delete(file);
                files++;
                bytes += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return new CacheCleared(files, bytes, problems);
    }

    public static string Describe(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / (1024.0 * 1024):0.0} MB",
    };

    private static List<string> SafeFiles(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
