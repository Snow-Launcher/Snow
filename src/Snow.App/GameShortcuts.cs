using System.Diagnostics;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public enum ShortcutPlace { Desktop, Menu }

public static class GameShortcuts
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Name(GameProfile profile) => GameNames.Clean(profile.DisplayName);

    public static string FileName(string name)
    {
        var safe = new System.Text.StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (c == ':') safe.Append(" -");
            else if (c >= ' ' && !WindowsInvalidFileNameChars.Contains(c)) safe.Append(c);
        }
        var collapsed = string.Join(' ', safe.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return collapsed.TrimEnd('.', ' ');
    }

    private const string WindowsInvalidFileNameChars = "<>\"/\\|?*";

    public static string LaunchArguments(GameProfile profile) => $"launch {profile.Id} --follow";

    public static string? CliPath()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "snow.exe", "Snow.exe" } : new[] { "snow", "Snow" };
        return names.Select(n => Path.Combine(AppContext.BaseDirectory, n)).Append(SelfUpdate.InstalledPath).FirstOrDefault(File.Exists);
    }

    public static string? ArtFile(GameProfile profile, params string[] names)
    {
        if (string.IsNullOrEmpty(profile.GameSlug)) return null;
        var dir = Path.Combine(LibraryService.DefaultArtDirectory, profile.GameSlug);
        return names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
    }

    public static string? SteamRoot()
    {
        if (OperatingSystem.IsWindows()) return WindowsSteamRoot();
        return new[]
        {
            Path.Combine(Home, ".steam", "steam"), Path.Combine(Home, ".local", "share", "Steam"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
        }.FirstOrDefault(d => Directory.Exists(Path.Combine(d, "userdata")));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsSteamRoot()
    {
        var path = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        return path is { Length: > 0 } && Directory.Exists(Path.Combine(path, "userdata")) ? Path.GetFullPath(path) : null;
    }

    public static IReadOnlyList<string> SteamUsers(string steamRoot) =>
        Directory.EnumerateDirectories(Path.Combine(steamRoot, "userdata"))
            .Where(d => Path.GetFileName(d) is var id && id != "0" && id.All(char.IsAsciiDigit))
            .ToList();

    public static bool SteamRunning
    {
        get
        {
            var processes = Process.GetProcessesByName("steam");
            try { return processes.Length > 0; }
            finally { foreach (var p in processes) p.Dispose(); }
        }
    }

    public static async Task<bool> CloseSteamAsync(string steamRoot)
    {
        var exe = OperatingSystem.IsWindows() ? Path.Combine(steamRoot, "steam.exe") : "steam";
        try { Process.Start(new ProcessStartInfo(exe, "-shutdown") { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { return false; }
        for (var i = 0; i < 60 && SteamRunning; i++) await Task.Delay(500).ConfigureAwait(false);
        return !SteamRunning;
    }

    public static SteamShortcut? SteamEntry(GameProfile profile)
    {
        if (CliPath() is not { } cli) return null;
        var root = DesktopExec.DotnetRoot() is { } dotnet ? $"DOTNET_ROOT=\"{dotnet}\" %command% " : "";
        return new SteamShortcut(Name(profile), cli, Path.GetDirectoryName(cli)!, root + LaunchArguments(profile),
            ArtFile(profile, "keyart-1x1.jpg", "cover.jpg"));
    }

    public static bool InSteam(GameProfile profile) =>
        SteamRoot() is { } root && SteamEntry(profile) is { } entry &&
        SteamUsers(root).Any(user => ReadShortcuts(user) is { } list && SteamShortcuts.Contains(list, entry.AppId));

    public static string? AddToSteam(GameProfile profile)
    {
        if (SteamRoot() is not { } root) return "Steam isn't installed for this user.";
        if (SteamRunning) return "Steam is running; it rewrites its shortcut list when it quits. Close Steam first.";
        if (SteamEntry(profile) is not { } entry) return "Snow's command line isn't installed; run: snow install";
        var users = SteamUsers(root);
        if (users.Count == 0) return "Sign in to Steam once first, so it has a user folder.";
        foreach (var user in users)
        {
            if (ReadShortcuts(user, out var problem) is not { } list) return problem;
            if (WriteShortcuts(user, SteamShortcuts.Upsert(list, entry)) is { } writeProblem) return writeProblem;
            CopyArt(profile, Path.Combine(user, "config", "grid"), entry.AppId);
        }
        return null;
    }

    public static string? RemoveFromSteam(GameProfile profile)
    {
        if (SteamRoot() is not { } root || SteamEntry(profile) is not { } entry) return null;
        if (SteamRunning) return "Steam is running; it rewrites its shortcut list when it quits. Close Steam first.";
        foreach (var user in SteamUsers(root))
        {
            if (ReadShortcuts(user) is not { } list || !SteamShortcuts.Remove(list, entry.AppId)) continue;
            if (WriteShortcuts(user, list) is { } problem) return problem;
            foreach (var art in GridNames(entry.AppId)) TryDelete(Path.Combine(user, "config", "grid", art));
        }
        return null;
    }

    private static string ShortcutsFile(string user) => Path.Combine(user, "config", "shortcuts.vdf");

    private static VdfMap? ReadShortcuts(string user) => ReadShortcuts(user, out _);

    private static VdfMap? ReadShortcuts(string user, out string? problem)
    {
        problem = null;
        var file = ShortcutsFile(user);
        if (!File.Exists(file)) return SteamShortcuts.Empty();
        try { return BinaryVdf.Read(File.ReadAllBytes(file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"Snow can't read Steam's shortcut list ({file}: {ex.Message}), so it left it alone.";
            return null;
        }
    }

    private static string? WriteShortcuts(string user, VdfMap list)
    {
        var file = ShortcutsFile(user);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (File.Exists(file)) File.Copy(file, file + ".snow-backup", overwrite: true);
            File.WriteAllBytes(file + ".tmp", BinaryVdf.Write(list));
            File.Move(file + ".tmp", file, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Snow couldn't write Steam's shortcut list ({ex.Message}).";
        }
    }

    private static IEnumerable<string> GridNames(uint appId) =>
        [$"{appId}p.jpg", $"{appId}.jpg", $"{appId}_hero.jpg"];

    private static void CopyArt(GameProfile profile, string grid, uint appId)
    {
        var pairs = new (string? From, string To)[]
        {
            (ArtFile(profile, "cover.jpg"), $"{appId}p.jpg"),
            (ArtFile(profile, "keyart.jpg", "cover.jpg"), $"{appId}.jpg"),
            (ArtFile(profile, "keyart.jpg"), $"{appId}_hero.jpg"),
        };
        foreach (var (from, to) in pairs)
        {
            if (from is null) continue;
            try
            {
                Directory.CreateDirectory(grid);
                File.Copy(from, Path.Combine(grid, to), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string DesktopFileName(GameProfile profile) => $"snow-game-{profile.Id}.desktop";

    private static string AppMenuFolder => Path.Combine(Home, ".local", "share", "applications");

    public static string DesktopFolder()
    {
        if (OperatingSystem.IsWindows()) return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var dirs = Path.Combine(Home, ".config", "user-dirs.dirs");
        try
        {
            if (File.Exists(dirs) && File.ReadLines(dirs).FirstOrDefault(l => l.StartsWith("XDG_DESKTOP_DIR=", StringComparison.Ordinal)) is { } line)
            {
                var value = line["XDG_DESKTOP_DIR=".Length..].Trim('"').Replace("$HOME", Home, StringComparison.Ordinal);
                if (Path.IsPathRooted(value)) return value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Path.Combine(Home, "Desktop");
    }

    public static string ShortcutFile(GameProfile profile, ShortcutPlace place) => OperatingSystem.IsWindows()
        ? Path.Combine(place == ShortcutPlace.Desktop ? DesktopFolder() : Environment.GetFolderPath(Environment.SpecialFolder.Programs), LnkName(profile))
        : Path.Combine(place == ShortcutPlace.Desktop ? DesktopFolder() : AppMenuFolder, DesktopFileName(profile));

    private static string LnkName(GameProfile profile) =>
        (FileName(Name(profile)) is { Length: > 0 } name ? name : FileName(profile.Id)) + ".lnk";

    public static bool HasShortcut(GameProfile profile, ShortcutPlace place) => File.Exists(ShortcutFile(profile, place));

    public static string DesktopEntry(GameProfile profile, string cli) =>
        "[Desktop Entry]\n" +
        "Type=Application\n" +
        $"Name={Name(profile)}\n" +
        $"Comment=Start {Name(profile)} with Snow\n" +
        $"Exec={DesktopExec.For(cli)} {LaunchArguments(profile)}\n" +
        $"Icon={ArtFile(profile, "keyart-1x1.jpg", "cover.jpg") ?? "snow-launcher"}\n" +
        "Terminal=false\n" +
        "Categories=Game;\n" +
        "StartupNotify=false\n";

    public static string? AddShortcut(GameProfile profile, ShortcutPlace place, string? gameExe = null)
    {
        if (CliPath() is not { } cli) return "Snow's command line isn't installed; run: snow install";
        var file = ShortcutFile(profile, place);
        if (OperatingSystem.IsWindows()) return WindowsShortcut(profile, cli, file, gameExe);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, DesktopEntry(profile, cli));
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                       UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            if (place == ShortcutPlace.Desktop) MarkTrusted(file);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"Snow couldn't write the shortcut ({ex.Message})."; }
    }

    public static void RemoveShortcut(GameProfile profile, ShortcutPlace place) => TryDelete(ShortcutFile(profile, place));

    private static void MarkTrusted(string file)
    {
        try
        {
            var start = new ProcessStartInfo("gio") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in new[] { "set", file, "metadata::trusted", "true" }) start.ArgumentList.Add(a);
            using var gio = Process.Start(start);
            gio?.WaitForExit(3000);
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsShortcut(GameProfile profile, string cli, string file, string? gameExe)
    {
        const string script = """
            $s = (New-Object -ComObject WScript.Shell).CreateShortcut($env:SNOW_LNK)
            $s.TargetPath = $env:SNOW_EXE; $s.Arguments = $env:SNOW_ARGS; $s.WorkingDirectory = Split-Path $env:SNOW_EXE
            $s.Description = $env:SNOW_DESC; $s.WindowStyle = 7
            if ($env:SNOW_ICON) { $s.IconLocation = "$env:SNOW_ICON,0" }; $s.Save()
            """;
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) start.ArgumentList.Add(a);
        start.Environment["SNOW_LNK"] = file;
        start.Environment["SNOW_EXE"] = cli;
        start.Environment["SNOW_ARGS"] = LaunchArguments(profile);
        start.Environment["SNOW_DESC"] = $"Start {Name(profile)} with Snow";
        start.Environment["SNOW_ICON"] = gameExe is not null && File.Exists(gameExe) ? gameExe
            : File.Exists(SelfUpdate.InstalledAppPath) ? SelfUpdate.InstalledAppPath : "";
        try
        {
            using var p = Process.Start(start);
            if (p is null || !p.WaitForExit(15000) || p.ExitCode != 0) return "Windows didn't create the shortcut.";
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex) { return $"Windows didn't create the shortcut ({ex.Message})."; }
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
