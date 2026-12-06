namespace Snow.Core.Game;

public sealed record LauncherLookup(string? ExePath, string? Problem)
{
    public string Parameters { get; init; } = "";

    public bool ExecuteElevated { get; init; }
}

public static class DipManifest
{
    public static string? FindLauncherExe(string installDir, string? executePathOverride = null) =>
        FindLauncher(installDir, executePathOverride).ExePath;

    public static LauncherLookup FindLauncher(string installDir, string? executePathOverride = null, bool? is64BitOs = null)
    {
        InstallerManifest.TryLoad(installDir, out var manifest, out var problem);
        return FindLauncher(installDir, manifest, Path.Combine(installDir, "__Installer", "installerdata.xml"), executePathOverride, problem, is64BitOs);
    }

    internal static LauncherLookup FindLauncher(string installDir, InstallerManifest? manifest, string manifestPath,
        string? executePathOverride = null, string? manifestProblem = null, bool? is64BitOs = null)
    {
        var listed = manifest is null ? new List<ManifestLauncher>() : Ordered(manifest, is64BitOs ?? Is64BitOs()).ToList();
        foreach (var launcher in listed)
        {
            var full = Snow.Core.Platform.HostPath.Combine(installDir, launcher.FilePath);
            if (File.Exists(full)) return new(full, null) { Parameters = launcher.Parameters, ExecuteElevated = launcher.ExecuteElevated };
        }

        var fromCatalog = FromExecutePathOverride(installDir, executePathOverride, manifest?.Touchup);
        if (fromCatalog is not null && File.Exists(fromCatalog)) return new(fromCatalog, null);

        var reasons = new List<string>();
        if (manifestProblem is not null) reasons.Add(manifestProblem);
        else if (listed.Count == 0) reasons.Add($"No launcher found in {manifestPath}.");
        else reasons.Add($"None of the launchers listed in {manifestPath} exist ({string.Join(", ", listed.Select(l => l.FilePath))}).");
        if (fromCatalog is not null) reasons.Add($"The catalog's executable ({fromCatalog}) does not exist either.");
        return new(null, string.Join(" ", reasons));
    }

    internal static IEnumerable<ManifestLauncher> Ordered(InstallerManifest manifest, bool is64BitOs) =>
        manifest.Launchers
            .Where(l => !InstallerManifest.IsInstallerProgram(l.FilePath, manifest.Touchup))
            .Where(l => l.FilePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Where(l => is64BitOs || !l.Requires64BitOs)
            .OrderBy(l => l.Trial)
            .ThenBy(l => l.Hidden)
            .ThenBy(l => l.ContentId.Length > 0)
            .ThenBy(l => is64BitOs && !l.Requires64BitOs);

    internal static string? FromExecutePathOverride(string installDir, string? executePathOverride, ManifestTouchup? touchup)
    {
        if (string.IsNullOrWhiteSpace(executePathOverride)) return null;
        var relative = InstallerManifest.WithoutInstallRoot(executePathOverride).Replace('/', '\\').TrimStart('\\');
        if (relative.Length == 0 || !relative.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (InstallerManifest.IsInstallerProgram(relative, touchup)) return null;
        return Snow.Core.Platform.HostPath.Combine(installDir, relative);
    }

    private static bool Is64BitOs() =>
        Snow.Core.Platform.Wine.IsNeeded ? Snow.Core.Platform.Wine.Is64BitPrefix : Environment.Is64BitOperatingSystem;
}
