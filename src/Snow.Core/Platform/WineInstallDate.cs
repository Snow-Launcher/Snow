namespace Snow.Core.Platform;

public static class WineInstallDate
{
    private const string FileName = "snow-install-date";

    public static string? Keep() => Wine.IsNeeded ? Keep(Wine.Prefix) : null;

    internal static string? Keep(string prefix)
    {
        var driveC = Path.Combine(prefix, "drive_c");
        var file = Path.Combine(prefix, FileName);
        try
        {
            if (!Directory.Exists(driveC)) return null;
            var current = Directory.GetLastWriteTimeUtc(driveC);
            if (Read(file) is not { } kept)
                IO.AtomicFile.WriteAllText(file, current.Ticks.ToString(CultureInfo.InvariantCulture));
            else if (kept != current)
                Directory.SetLastWriteTimeUtc(driveC, kept);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Snow couldn't keep the Wine prefix's install date, so older games may need a new license: {ex.Message}";
        }
    }

    private static DateTime? Read(string file) =>
        File.Exists(file)
        && long.TryParse(File.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
        && ticks > 0 && ticks <= DateTime.MaxValue.Ticks
            ? new DateTime(ticks, DateTimeKind.Utc)
            : null;
}
