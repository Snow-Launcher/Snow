using System.Diagnostics;
using System.Text.RegularExpressions;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed partial record UninstallPlan(GameInstall Install, long Bytes, string? Uninstaller, IReadOnlyList<string> RegistryKeys)
{
    public GameProfile Profile => Install.Profile;
    public string Dir => Install.InstallDir;

    public string? SteamAppId => Uninstaller is { } command && SteamUninstall().Match(command) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"steam://uninstall/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SteamUninstall();
}

public sealed class GameUninstall(IWineEnvironment wine, IMachineRegistry registry, ISettingsStore settingsStore)
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string GameUxKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameUX\Games";
    private static readonly HashSet<string> SharedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Program Files", "Program Files (x86)", "EA Games", "ProgramData", "Users", "Windows",
    };
    private static readonly TimeSpan UninstallerStall = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan UninstallerOverall = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan UninstallerPoll = TimeSpan.FromSeconds(10);

    internal TimeSpan SteamPoll { get; init; } = TimeSpan.FromSeconds(1);
    internal TimeSpan SteamAnswer { get; init; } = TimeSpan.FromMinutes(3);
    internal Action<string, string> StartSteam { get; init; } = (exe, arguments) =>
    {
        using var process = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true });
    };

    public static long DlcSize(DlcStatus dlc)
    {
        try { return Directory.Exists(dlc.Dir) ? new DirectoryInfo(dlc.Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    public static async Task<bool> RemoveDlcAsync(GameInstall install, DlcStatus dlc, GameFolderAccess access, IReporter reporter)
    {
        if (!DlcsInBase.OwnFolder(install.InstallDir, dlc.Dir))
        {
            reporter.Warn($"{dlc.Dlc.Name}: its folder isn't inside the game's ({dlc.Dir}); left alone.");
            return false;
        }
        if (!await access.EnsureAsync(install.Profile.DisplayName, install.InstallDir, reporter).ConfigureAwait(false)) return false;
        try
        {
            if (Directory.Exists(dlc.Dir)) Directory.Delete(dlc.Dir, recursive: true);
            InstalledBuild.ForgetDlc(install.InstallDir, dlc.Dlc.OfferId);
            reporter.Info($"{dlc.Dlc.Name} is uninstalled.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reporter.Warn($"{dlc.Dlc.Name}: couldn't remove it ({ex.Message}).");
            return false;
        }
    }

    public UninstallPlan Plan(GameInstall install)
    {
        using var wineScope = wine.ForGame(install.Profile.Id);
        long bytes = 0;
        try { bytes = new DirectoryInfo(install.InstallDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var gamePath = wine.ToGamePath(install.InstallDir);
        string? uninstaller = null;
        var keys = new List<string>();
        var manifestEntry = ManifestUninstallEntry(install.InstallDir);
        foreach (var (key, values) in registry.SubKeys(UninstallKey))
            if (values.TryGetValue("InstallLocation", out var location) && SamePath(location, gamePath)
                || manifestEntry is not null && key.EndsWith("\\" + manifestEntry, StringComparison.OrdinalIgnoreCase))
            {
                keys.Add(key);
                var command = values.GetValueOrDefault("UninstallString");
                if (uninstaller is null || command?.Contains("steam://uninstall/", StringComparison.OrdinalIgnoreCase) == true) uninstaller = command;
            }
        foreach (var (key, values) in registry.SubKeys(GameUxKey))
            if (values.TryGetValue("ConfigApplicationPath", out var app) && SamePath(app, gamePath))
                keys.Add(key);
        keys.AddRange(new[] { install.Profile.RegistryKey, install.Profile.RegistryKeyFallback }.Where(k => !string.IsNullOrEmpty(k)));
        return new UninstallPlan(install, bytes, uninstaller, keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    internal static string? ManifestUninstallEntry(string installDir)
    {
        if (InstallerManifest.Load(installDir)?.UninstallRegistryPath is not { } path) return null;
        var reference = path.Trim().TrimStart('[').TrimEnd(']');
        var parts = reference.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(parts, p => p.Equals("Uninstall", StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < parts.Length ? parts[at + 1] : null;
    }

    public async Task<bool> RunAsync(UninstallPlan plan, IReporter reporter, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(plan.Profile.Id);
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(plan.Dir)) { reporter.Warn($"{plan.Profile.DisplayName} is running; close it first."); return false; }
        if (!LooksLikeGameFolder(plan.Install)) { reporter.Warn($"{plan.Dir} doesn't look like the game's own folder; not touching it."); return false; }

        if (plan.SteamAppId is { } steamAppId)
        {
            if (!await LetSteamUninstallAsync(plan, steamAppId, reporter, cancellationToken).ConfigureAwait(false)) return false;
        }
        else if (plan.Uninstaller is { } command && SplitCommand(command) is var (exe, arguments) && wine.FromGamePath(exe) is { } hostExe && File.Exists(hostExe))
        {
            reporter.Info($"Running {plan.Profile.DisplayName}'s uninstaller ...");
            if (!arguments.Contains("-quiet", StringComparison.OrdinalIgnoreCase)) arguments = (arguments + " -quiet").Trim();
            var outcome = await RunUninstallerAsync(hostExe, arguments, plan.Dir, cancellationToken).ConfigureAwait(false);
            reporter.Info(outcome.ExitCode is { } code ? $"  Done (exit code {code})." : "  " + outcome.Problem);
            if (outcome.ExitCode is null) ReportSkippedUninstallerWork(plan, reporter);
        }

        var ok = true;
        if (Directory.Exists(plan.Dir))
        {
            reporter.Info($"Deleting {plan.Dir} ...");
            try { Directory.Delete(plan.Dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                reporter.Warn($"  Couldn't delete everything: {ex.Message}");
                ok = false;
            }
        }
        if (plan.SteamAppId is null && plan.Uninstaller is { } u && SplitCommand(u) is var (uExe, _) && wine.FromGamePath(uExe) is { } uHost &&
            Path.GetDirectoryName(uHost) is { } uDir && Directory.Exists(uDir) &&
            Path.GetFileName(Path.GetDirectoryName(uDir)) is "EAInstaller")
        {
            try { Directory.Delete(uDir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        foreach (var key in plan.SteamAppId is null ? plan.RegistryKeys : [])
            if (!registry.DeleteKey(key)) { reporter.Warn($"  Couldn't remove the registry key {key}."); ok = false; }

        if (settingsStore.Load().GameLanguages.ContainsKey(plan.Profile.Id))
            settingsStore.Update(settings =>
            {
                var languages = new Dictionary<string, string>(settings.GameLanguages, StringComparer.OrdinalIgnoreCase);
                languages.Remove(plan.Profile.Id);
                return settings with { GameLanguages = languages };
            });
        UpdateWatch.Forget(plan.Profile.Id);

        reporter.Info(ok ? $"{plan.Profile.DisplayName} is uninstalled." : $"{plan.Profile.DisplayName} is uninstalled, with leftovers (see above).");
        return ok;
    }

    private async Task<bool> LetSteamUninstallAsync(UninstallPlan plan, string appId, IReporter reporter, CancellationToken cancellationToken)
    {
        var name = plan.Profile.DisplayName;
        var steamApps = Path.GetDirectoryName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(plan.Dir))));
        var manifest = Path.Combine(steamApps ?? "", $"appmanifest_{appId}.acf");
        if (!File.Exists(manifest)) return true;

        reporter.Info($"Steam uninstalls {name}. Confirm it in Steam's window.");
        try
        {
            var (exe, arguments) = SplitCommand(plan.Uninstaller!)!.Value;
            StartSteam(exe, arguments);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            reporter.Warn($"Steam couldn't be started ({ex.Message}). Uninstall {name} in Steam.");
            return false;
        }
        for (var waited = Stopwatch.StartNew(); File.Exists(manifest);)
        {
            var started = !File.Exists(plan.Install.ExecutablePath);
            if (waited.Elapsed > (started ? UninstallerOverall : SteamAnswer))
            {
                reporter.Warn($"Steam hasn't uninstalled {name}, so it's still there. Try again and confirm it in Steam's window.");
                return false;
            }
            await Task.Delay(SteamPoll, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    private sealed record UninstallerOutcome(int? ExitCode, string? Problem);

    private async Task<UninstallerOutcome> RunUninstallerAsync(string hostExe, string arguments, string gameDir, CancellationToken cancellationToken)
    {
        var start = wine.IsNeeded
            ? wine.StartInfo(hostExe, arguments, Path.GetDirectoryName(hostExe)!)
            : new ProcessStartInfo(hostExe, arguments) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(hostExe)! };
        Process? process;
        try { process = wine.IsNeeded ? Wine.StartQuietly(start) : Process.Start(start); }
        catch (System.ComponentModel.Win32Exception ex) { return new UninstallerOutcome(null, $"It couldn't be started ({ex.Message}); removing the game directly."); }
        if (process is null) return new UninstallerOutcome(null, "It couldn't be started; removing the game directly.");
        using (process)
        {
            var exited = process.WaitForExitAsync(cancellationToken);
            var started = DateTime.UtcNow;
            var lastChange = started;
            var activity = Activity(process, gameDir);
            while (!exited.IsCompleted)
            {
                await Task.WhenAny(exited, Task.Delay(UninstallerPoll, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (exited.IsCompleted) break;
                var now = DateTime.UtcNow;
                var current = Activity(process, gameDir);
                if (current != activity) { activity = current; lastChange = now; }
                if (now - lastChange > UninstallerStall)
                    return End(process, $"It did nothing (no files removed, no CPU use) for {UninstallerStall.TotalMinutes:0} minutes and was ended; removing the rest directly.");
                if (now - started > UninstallerOverall)
                    return End(process, $"It was still running after {UninstallerOverall.TotalMinutes:0} minutes and was ended; removing the rest directly.");
            }
            await exited.ConfigureAwait(false);
            return new UninstallerOutcome(process.ExitCode, null);
        }
    }

    private static UninstallerOutcome End(Process process, string problem)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        return new UninstallerOutcome(null, problem);
    }

    private static (int Files, long Bytes, TimeSpan Cpu) Activity(Process process, string gameDir)
    {
        var (files, bytes) = (0, 0L);
        try
        {
            if (Directory.Exists(gameDir))
                foreach (var f in new DirectoryInfo(gameDir).EnumerateFiles("*", SearchOption.AllDirectories)) { files++; bytes += f.Length; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var cpu = TimeSpan.Zero;
        try { process.Refresh(); cpu = process.TotalProcessorTime; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        return (files, bytes, cpu);
    }

    private static void ReportSkippedUninstallerWork(UninstallPlan plan, IReporter reporter)
    {
        var known = plan.RegistryKeys.Count == 0 ? "" : $" and these registry keys: {string.Join(", ", plan.RegistryKeys)}";
        reporter.Warn($"  The uninstaller didn't finish. Snow removes the game folder{known}.");
        reporter.Warn("  Anything else it would have undone (shortcuts, shared runtimes, other registry entries) may be left behind.");
    }

    internal static bool LooksLikeGameFolder(GameInstall install)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(install.InstallDir));
        var isGame = File.Exists(install.ExecutablePath) && install.ExecutablePath.StartsWith(dir, StringComparison.Ordinal) ||
                     File.Exists(Path.Combine(dir, "__Installer", "installerdata.xml"));
        return isGame && !IsSharedFolder(dir);
    }

    internal static bool IsSharedFolder(string dir)
    {
        var depth = dir.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length;
        var topLevel = OperatingSystem.IsWindows() ? 2 : 3;
        return depth < topLevel || SharedFolderNames.Contains(Path.GetFileName(dir)) ||
               dir == Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ||
               depth == topLevel && HoldsOtherGames(dir);
    }

    internal static bool HoldsOtherGames(string dir) =>
        Directory.Exists(dir) && Directory.EnumerateDirectories(dir).Any(d => File.Exists(Path.Combine(d, "__Installer", "installerdata.xml")));

    internal static (string Exe, string Arguments)? SplitCommand(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end < 0 ? null : (command[1..end], command[(end + 1)..].Trim());
        }
        var space = command.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
        return space < 0 ? (command, "") : (command[..(space + 4)], command[(space + 5)..].Trim());
    }

    public static int ForgetGameExplorerEntries(IMachineRegistry registry, string gamePath)
    {
        var removed = 0;
        foreach (var (key, values) in registry.SubKeys(GameUxKey))
            if (values.TryGetValue("ConfigApplicationPath", out var app) && SamePath(app, gamePath) && registry.DeleteKey(key))
                removed++;
        return removed;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.Replace('/', '\\').TrimEnd('\\'), b.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
