namespace Snow.Core.Platform;

public static class HostPath
{
    public static string Combine(string baseDir, string windowsRelative)
    {
        var rel = windowsRelative.Replace('\\', '/').Trim('/');
        if (OperatingSystem.IsWindows()) rel = rel.Replace('/', '\\');
        return ResolveCase(rel.Length == 0 ? baseDir : Path.Combine(baseDir, rel));
    }

    public static string ResolveCase(string path)
    {
        if (OperatingSystem.IsWindows() || File.Exists(path) || Directory.Exists(path)) return path;

        var full = Path.GetFullPath(path);
        var current = "/";
        foreach (var segment in full.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var exact = Path.Combine(current, segment);
            if (File.Exists(exact) || Directory.Exists(exact)) { current = exact; continue; }
            string? match = null;
            try
            {
                match = Directory.EnumerateFileSystemEntries(current)
                    .FirstOrDefault(e => string.Equals(Path.GetFileName(e), segment, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (match is null) return path;
            current = match;
        }
        return current;
    }
}
