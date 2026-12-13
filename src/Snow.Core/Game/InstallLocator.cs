using Snow.Core.Platform;

namespace Snow.Core.Game;

public sealed class InstallLocator(IWineEnvironment wine, IMachineRegistry registry)
{
    public GameInstall? Locate(GameProfile profile, string? configuredDir)
    {
        using var wineScope = wine.ForGame(profile.Id);
        if (!string.IsNullOrWhiteSpace(configuredDir))
        {
            return Validate(profile, configuredDir) is { } chosen ? Marked(chosen) : null;
        }
        return LocateRegistered(profile) ?? (LocateBySearch(profile, recordedOnly: HasRegistryKey(profile)) is { } found ? Marked(found) : null);
    }

    private GameInstall Marked(GameInstall install) =>
        wine.IsNeeded && !IsRegisteredIn(wine.Prefix, install.Profile, install.InstallDir) && HasSetupStep(install.Profile, install.InstallDir)
            ? install with { NeedsSetup = true }
            : install;

    public static bool HasSetupStep(GameProfile profile, string installDir) =>
        HasRegistryKey(profile) && File.Exists(Path.Combine(installDir, "__Installer", "installerdata.xml"));

    public static bool IsRegisteredIn(string prefix, GameProfile profile, string installDir)
    {
        var systemReg = Path.Combine(prefix, "system.reg");
        foreach (var key in new[] { profile.RegistryKey, profile.RegistryKeyFallback }.Where(k => !string.IsNullOrEmpty(k)).Distinct())
            if (WineRegistry.GetMachineString(systemReg, key, profile.RegistryValue) is { } value &&
                InPrefix(prefix, value) is { } dir &&
                string.Equals(Path.TrimEndingDirectorySeparator(dir), Path.TrimEndingDirectorySeparator(installDir), StringComparison.Ordinal))
                return true;
        return false;
    }

    private static string? InPrefix(string prefix, string windowsPath)
    {
        if (windowsPath.StartsWith('/')) return windowsPath;
        if (windowsPath.Length < 2 || windowsPath[1] != ':' || !char.IsLetter(windowsPath[0])) return null;
        var drive = new DirectoryInfo(Path.Combine(prefix, "dosdevices", char.ToLowerInvariant(windowsPath[0]) + ":"));
        string root;
        try
        {
            if (!drive.Exists) return null;
            root = drive.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? drive.FullName;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        var rest = windowsPath[2..].Replace('\\', '/').Trim('/');
        return HostPath.ResolveCase(rest.Length == 0 ? root : Path.Combine(root, rest));
    }

    public GameInstall? FindCopy(GameProfile profile)
    {
        using var wineScope = wine.ForGame(profile.Id);
        return LocateBySearch(profile, recordedOnly: false) is { } copy && Locate(profile, null) is null ? copy : null;
    }

    private static bool HasRegistryKey(GameProfile profile) =>
        !string.IsNullOrEmpty(profile.RegistryValue) && (!string.IsNullOrEmpty(profile.RegistryKey) || !string.IsNullOrEmpty(profile.RegistryKeyFallback));

    public static string FolderFor(GameProfile profile) => FolderName(profile);

    public string DefaultDirectory(GameProfile profile, string? gamesRoot)
    {
        if (!string.IsNullOrWhiteSpace(gamesRoot)) return Path.Combine(gamesRoot, FolderName(profile));
        if (wine.IsNeeded && wine.GamesRoot is { } snowGames) return Path.Combine(snowGames, FolderName(profile));
        var programFiles = wine.IsNeeded
            ? Path.Combine(wine.DriveC, "Program Files")
            : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Path.Combine(programFiles, "EA Games", FolderName(profile));
    }

    private static readonly HashSet<char> InvalidFolderChars =
        Path.GetInvalidFileNameChars().Concat(new[] { '\\', ':', '*', '?', '"', '<', '>', '|', '™', '®' }).ToHashSet();

    private static string FolderName(GameProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.InstallFolder)) return profile.InstallFolder;
        return new string(profile.DisplayName.Where(c => !InvalidFolderChars.Contains(c)).ToArray()).Trim();
    }

    public GameInstall? LocateRegistered(GameProfile profile)
    {
        var keys = new[] { profile.RegistryKey, profile.RegistryKeyFallback }.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
        var named = false;
        foreach (var keyPath in keys)
            foreach (var dir in registry.GetStrings(keyPath, profile.RegistryValue))
            {
                named = true;
                if (Validate(profile, dir) is { } install) return install;
            }
        if (!named || !wine.IsNeeded) return null;
        foreach (var keyPath in keys)
            foreach (var view in new[] { keyPath, WowTwin(keyPath) }.OfType<string>())
                if (registry.QueryLive(view, profile.RegistryValue) is { } live && Validate(profile, live) is { } found)
                    return found;
        return null;
    }

    private GameInstall? LocateBySearch(GameProfile profile, bool recordedOnly)
    {
        GameInstall? Counted(string dir, bool fullyInstalled = false) => Validate(profile, dir) is { } found && (!recordedOnly || fullyInstalled || InstalledBuild.HasRecord(found.InstallDir)) ? found : null;
        string[][] subRoots =
        {
            new[] { "Games" }, new[] { "Origin Games" }, new[] { "EA Games" },
            new[] { "Program Files", "EA Games" }, new[] { "Program Files", "Origin Games" },
            new[] { "Program Files (x86)", "EA Games" }, new[] { "Program Files (x86)", "Origin Games" },
        };
        if (wine.IsNeeded && wine.GamesRoot is { } snowGames && Counted(Path.Combine(snowGames, FolderName(profile))) is { } own)
            return own;
        var others = wine.IsNeeded ? wine.OtherLauncherGames : [];
        foreach (var root in SearchRoots(others))
        {
            foreach (var sub in subRoots)
            {
                var dir = Path.Combine(new[] { root }.Concat(sub).Append(FolderName(profile)).ToArray());
                if (Counted(dir) is { } install) return install;
            }
        }
        foreach (var (game, dir) in others.SelectMany(g => g.Folders.Select(f => (g, f))))
            if (Counted(dir, game.FullyInstalled) is { } install) return install;
        return null;
    }

    private IEnumerable<string> SearchRoots(IReadOnlyList<OtherLauncherGame> others) => OperatingSystem.IsWindows()
        ? SafeDrives()
        : new[] { wine.DriveC, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }
            .Concat(wine.IsNeeded
                ? wine.OtherPrefixes.Concat(others.Select(g => g.Prefix).OfType<string>()).Distinct(StringComparer.Ordinal).Select(p => Path.Combine(p, "drive_c"))
                : []);

    public OtherLauncherGame? OtherLauncherHolding(string installDir)
    {
        if (!wine.IsNeeded) return null;
        var dir = Path.TrimEndingDirectorySeparator(installDir);
        var others = wine.OtherLauncherGames;
        return others.FirstOrDefault(g => g.Folders.Any(f => string.Equals(Path.TrimEndingDirectorySeparator(f), dir, StringComparison.Ordinal)))
               ?? others.FirstOrDefault(g => g.Prefix is { } prefix && IsUnder(installDir, prefix));
    }

    public string? OtherPrefixHolding(string installDir)
    {
        if (!wine.IsNeeded || IsUnder(installDir, wine.Prefix)) return null;
        return wine.OtherPrefixes.FirstOrDefault(p => IsUnder(installDir, p));
    }

    private static bool IsUnder(string path, string root)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return dir.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static IEnumerable<string> SafeDrives()
    {
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var d in drives)
        {
            string? root = null;
            try { if (d.IsReady && d.DriveType == DriveType.Fixed) root = d.RootDirectory.FullName; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { root = null; }
            if (root is not null) yield return root;
        }
    }

    public GameInstall? Validate(GameProfile profile, string directory)
    {
        if (string.IsNullOrEmpty(profile.ExecutableName)) return null;
        directory = wine.FromGamePath(directory) ?? directory;
        directory = HostPath.ResolveCase(directory);
        if (!Directory.Exists(directory)) return null;
        var unfinished = InstalledBuild.Unfinished(directory);
        if (unfinished == Work.Install) return null;
        var checkPath = HostPath.Combine(directory, profile.ExecutableName);
        if (!File.Exists(checkPath)) return null;

        var everyGameHasIt = InstallerManifest.IsInstallerProgram(profile.ExecutableName);
        if (everyGameHasIt && InstallerManifest.Load(directory)?.IsFor(profile) != true) return null;
        if (profile.ExecutableName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !everyGameHasIt)
            return new GameInstall(profile, directory, checkPath) { UpdateUnfinished = unfinished == Work.Update };
        var launcher = DipManifest.FindLauncher(directory, profile.ExecutePathOverride,
            wine.IsNeeded ? wine.Is64BitPrefix : Environment.Is64BitOperatingSystem);
        return launcher.ExePath is { } exe
            ? new GameInstall(profile, directory, exe) { LaunchParameters = launcher.Parameters, ExecuteElevated = launcher.ExecuteElevated, UpdateUnfinished = unfinished == Work.Update }
            : null;
    }

    private static string? WowTwin(string keyPath) =>
        keyPath.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase) && !keyPath.StartsWith(@"SOFTWARE\Wow6432Node\", StringComparison.OrdinalIgnoreCase)
            ? @"SOFTWARE\Wow6432Node\" + keyPath[9..] : null;
}
