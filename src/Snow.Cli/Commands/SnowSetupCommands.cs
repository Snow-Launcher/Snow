namespace Snow.Cli;

internal sealed class SnowSetupCommands(AccountStore store, AccountCommands accounts, Notifications notifications)
{
    internal static async Task<int> SelfUpdateAsync(string[] args)
    {
        Console.WriteLine($"Snow {SelfUpdate.CurrentText}.");
        SnowRelease? release;
        try { release = await SelfUpdate.CheckAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Couldn't check for a new Snow: {ex.Message}");
            return 1;
        }
        if (release is null) { Console.WriteLine("It's the newest."); return 0; }
        Console.WriteLine($"Snow {release.Version.ToString(3)} is out{(release.NotesUrl is { } notes ? $": {notes}" : "")}.");
        if (args.Contains("--check")) { Console.WriteLine("Install it: snow self-update"); return 0; }
        var hostRunning = await HostControl.IsRunningAsync();
        if (!await SelfUpdate.ApplyAsync(release, ConsoleReporter.Instance)) return 1;
        if (hostRunning && await HostControl.TryRunAsync(new HostCommand("restart"), new QuietReporter()) is not 0)
            Console.WriteLine("Restart serve (after your game) to use it.");
        return 0;
    }

    internal static void TryAutoRegisterScheme()
    {
        try
        {
            var installed = InstalledExePath();
            if (HandlerExe(Environment.ProcessPath, installed, File.Exists(installed)) is not { } exe) return;
            if (SnowScheme.Register(exe).Problem is { } problem) Console.Error.WriteLine($"Warning: {problem}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"Warning: could not point {SnowScheme.Scheme}:// links at Snow, so they will not open it: {ex.Message}");
        }
    }

    internal static string? HandlerExe(string? processPath, string installedPath, bool installedExists)
    {
        if (installedExists) return installedPath;
        if (processPath is null || processPath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase) ||
            processPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return null;
        return processPath;
    }

    internal static int Uninstall(string[] args)
    {
        var failed = false;
        if (AppRunning(SelfUpdate.InstalledAppPath))
        {
            Console.Error.WriteLine("Snow's app is running; nothing was removed. Quit it first (tray: Quit Snow), then run snow uninstall again.");
            return 1;
        }

        if (Snow.LocalServer.EaClientRedirect.HasLeftover)
        {
            if (OperatingSystem.IsWindows() && !Snow.Core.Platform.Wine.IsNeeded && !IsElevated())
            {
                Console.WriteLine("Restoring the EA app's client path (needs administrator)...");
                CliSupport.RunElevated("stub-ea off");
            }
            else
            {
                try { new Snow.LocalServer.EaClientRedirect().Dispose(); }
                catch (Exception ex) { failed = true; Console.Error.WriteLine($"Could not restore the EA client stub: {ex.Message}"); }
            }
            if (Snow.LocalServer.EaClientRedirect.HasLeftover)
            {
                failed = true;
                Console.Error.WriteLine("The EA app still can't launch games: its client path is stubbed. Run snow uninstall again as administrator to restore it.");
            }
            else Console.WriteLine("Restored the EA client registry values Snow had stubbed.");
        }

        if (MenuEntry.Remove()) Console.WriteLine("Removed Snow from the app menu.");
        if (SnowScheme.Unregister()) Console.WriteLine($"Removed the {SnowScheme.Scheme}:// link handler.");
        if (Snow.Core.Platform.DiscordLaunchScheme.UnregisterAll(SelfUpdate.InstalledAppPath) is > 0 and var discord)
            Console.WriteLine($"Removed {discord} Discord join handler{(discord == 1 ? "" : "s")}.");
        if (Link2EaScheme.Release()) Console.WriteLine($"Gave the {Link2EaScheme.Scheme}:// link back to the EA app.");
        if (QrcScheme.Unregister()) Console.WriteLine($"Removed the {QrcScheme.Scheme}:// login handler.");

        var target = InstalledExePath();
        var dir = Path.GetDirectoryName(target)!;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (UserPath.Remove(dir)) Console.WriteLine($"Removed {dir} from your user PATH.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed = true;
                Console.Error.WriteLine($"Could not remove {dir} from your user PATH: {ex.Message}");
            }
        }

        if (Snow.Core.Platform.Wine.IsNeeded && Snow.Core.Platform.Wine.PrefixExists)
            Console.WriteLine($"Wine prefixes and games are not touched (current prefix: {Snow.Core.Platform.Wine.Prefix}).");
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow");
        if (args.Contains("--purge"))
        {
            var snapProfile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "snap", "firefox", "common", "snow-battlelog");
            foreach (var d in new[] { data, snapProfile }.Where(Directory.Exists))
            {
                try
                {
                    Directory.Delete(d, recursive: true);
                    Console.WriteLine($"Deleted {d}.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    Console.Error.WriteLine($"Could not delete {d} ({ex.Message}); delete it yourself.");
                }
            }
        }
        else if (Directory.Exists(data))
        {
            Console.WriteLine($"Kept your accounts, settings and saved licenses in {data} (remove them too: snow uninstall --purge).");
        }

        var app = SelfUpdate.InstalledAppPath;
        if (File.Exists(app))
        {
            try
            {
                File.Delete(app);
                Console.WriteLine($"Removed {app}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed = true;
                Console.Error.WriteLine($"Could not remove {app} ({ex.Message}). Quit Snow's app (tray: Quit Snow), then run snow uninstall again.");
            }
        }

        if (File.Exists(target))
        {
            var running = string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), target,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (running && OperatingSystem.IsWindows())
            {
                DeleteAfterExit(target, dir);
                Console.WriteLine($"{target} is removed as soon as this Snow has exited.");
            }
            else
            {
                try
                {
                    File.Delete(target);
                    if (OperatingSystem.IsWindows() && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                    Console.WriteLine($"Removed {target}.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    Console.Error.WriteLine($"Could not remove {target} ({ex.Message}).");
                }
            }
        }
        else
        {
            Console.WriteLine($"{target} isn't installed.");
        }

        return failed ? 1 : 0;
    }

    internal static int Cache(string[] args)
    {
        if (!args.Contains("clear"))
        {
            Console.WriteLine($"Cached game details, covers, avatars and the last update check: {SnowCache.Describe(SnowCache.Size())}. Clear with: snow cache clear");
            return 0;
        }
        var cleared = SnowCache.Clear();
        Console.WriteLine($"Cleared {cleared.Files} files ({SnowCache.Describe(cleared.Bytes)}). Snow fetches them again when it needs them.");
        foreach (var problem in cleared.Problems) Console.Error.WriteLine($"  not removed: {problem}");
        return cleared.Problems.Count == 0 ? 0 : 1;
    }

    internal static int StubEa(string[] args)
    {
        var turnOff = args.Contains("off");
        if (Snow.Core.Platform.Wine.IsNeeded)
        {
            Console.WriteLine("Under Wine the EA client stub is applied per game at launch; nothing to change here.");
            return 0;
        }
        if (!turnOff && !args.Contains("on"))
        {
            Console.WriteLine(Snow.LocalServer.EaClientRedirect.IsApplied
                ? "The EA app is disabled for game launches; games launch through Snow. Undo: snow stub-ea off"
                : "The EA app still launches games. Disable it: snow stub-ea on   (needs admin once)");
            return 0;
        }
        if (turnOff && !Snow.LocalServer.EaClientRedirect.HasLeftover)
        {
            Link2EaScheme.Release();
            Console.WriteLine("The EA client stub isn't applied.");
            return 0;
        }
        if (!turnOff && HandlerExe(Environment.ProcessPath, InstalledExePath(), File.Exists(InstalledExePath())) is { } handler)
            Link2EaScheme.Take(handler);
        if (OperatingSystem.IsWindows() && !IsElevated())
        {
            var code = CliSupport.RunElevated(turnOff ? "stub-ea off" : "stub-ea on");
            if (turnOff && code == 0) Link2EaScheme.Release();
            Console.WriteLine(code == 0
                ? turnOff
                    ? "Restored the EA app's client path; it launches games again."
                    : "EA app disabled; games launch through Snow (undo: snow stub-ea off)."
                : $"The elevated step did not complete (exit {code}). Run as administrator: snow stub-ea {(turnOff ? "off" : "on")}.");
            return code;
        }
        var redirect = new Snow.LocalServer.EaClientRedirect();
        if (turnOff)
        {
            redirect.Dispose();
            if (Snow.LocalServer.EaClientRedirect.HasLeftover) { Console.Error.WriteLine("Could not restore the EA client registry values."); return 1; }
            Link2EaScheme.Release();
            Console.WriteLine("Restored the EA app's client path.");
            return 0;
        }
        if (redirect.Apply(out var message)) { Console.WriteLine(message); return 0; }
        Console.Error.WriteLine(message);
        return 1;
    }

    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return true;
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private static bool AppRunning(string appPath)
    {
        if (!File.Exists(appPath)) return false;
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(appPath)))
        {
            try
            {
                if (string.Equals(process.MainModule?.FileName, appPath,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            finally { process.Dispose(); }
        }
        return false;
    }

    private static void DeleteAfterExit(string target, string dir)
    {
        static string Quoted(string path) => "'" + path.Replace("'", "''", StringComparison.Ordinal) + "'";
        var script =
            $"Wait-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue; " +
            $"$file = {Quoted(target)}; $dir = {Quoted(dir)}; " +
            "for ($i = 0; $i -lt 60 -and (Test-Path -LiteralPath $file); $i++) { " +
            "Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue; " +
            "if (Test-Path -LiteralPath $file) { Start-Sleep -Seconds 1 } }; " +
            "if ((Test-Path -LiteralPath $dir) -and -not (Get-ChildItem -LiteralPath $dir -Force)) { Remove-Item -LiteralPath $dir -Force }";
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
        { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
    }

    private static string InstalledExePath() => SelfUpdate.InstalledPath;

    internal static bool IsDownloadedCopy()
    {
        var exe = Environment.ProcessPath;
        if (exe is null || exe.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase) || exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return false;
        if (File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "Snow.dll"))) return false;
        if (!OperatingSystem.IsWindows() && exe.StartsWith("/usr/", StringComparison.Ordinal)) return false;
        return !string.Equals(Path.GetFullPath(exe), InstalledExePath(), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    internal async Task<int> FirstRunAsync()
    {
        var talk = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        Console.WriteLine($"Installing Snow {SelfUpdate.CurrentText} ...");
        var code = await InstallAsync();
        if (code == 0)
        {
            if (!talk)
            {
                notifications.Show(NotificationKind.Updates, "Snow is installed", "Find it in your app menu as Snow.");
                MenuEntry.Start();
                return 0;
            }
            if (await store.GetActiveAsync(CancellationToken.None) is null)
            {
                Console.Write("Sign in to your EA account now? [Y/n] ");
                if ((Console.ReadLine() ?? "").Trim().ToLowerInvariant() is "" or "y" or "yes")
                    code = await accounts.LoginActiveAsync();
            }
            Console.WriteLine();
            Console.WriteLine("Done. Start Snow from your app menu, or run: snow serve");
        }
        if (OperatingSystem.IsWindows())
        {
            Console.Write("Press Enter to close.");
            Console.ReadLine();
        }
        return code;
    }

    internal static async Task<int> InstallAsync()
    {
        var exe = Environment.ProcessPath;
        if (exe is null || exe.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase) ||
            exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "Snow.dll")))
        {
            Console.Error.WriteLine("Install from a published build: dotnet publish src/Snow.Cli -c Release, then run the published Snow with `install`.");
            return 1;
        }

        var target = InstalledExePath();
        var dir = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dir);
        if (!string.Equals(Path.GetFullPath(exe), target, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            try { File.Copy(exe, target, overwrite: true); }
            catch (IOException ex) { Console.Error.WriteLine($"Could not replace {target} (is snow still running?): {ex.Message}"); return 1; }
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                             UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                             UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        if (!await InstallAppAsync(exe)) Console.WriteLine("Without the app, Snow's menu entry opens `snow serve` in a terminal.");
        if (SnowScheme.Register(target).Problem is { } schemeProblem)
        {
            Console.WriteLine($"Installed {target}.");
            Console.Error.WriteLine(schemeProblem);
        }
        else Console.WriteLine($"Installed {target} (and pointed {SnowScheme.Scheme}:// at it).");
        if (MenuEntry.Create(target)) Console.WriteLine("Added Snow to your app menu.");

        if (OperatingSystem.IsWindows() && !Snow.LocalServer.EaClientRedirect.HasLeftover)
        {
            Console.WriteLine("Disabling the EA app so games launch straight through Snow (needs administrator once)...");
            StubEa(["on"]);
        }

        static bool OnPath(string? path, string dir) => (path ?? "").Split(Path.PathSeparator)
            .Any(p => string.Equals(p.TrimEnd(Path.DirectorySeparatorChar), dir, StringComparison.Ordinal));

        if (OperatingSystem.IsWindows())
        {
            bool added;
            try { added = UserPath.Add(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Console.Error.WriteLine($"Could not add {dir} to your user PATH ({ex.Message}); run it as {target}.");
                return 0;
            }
            if (added)
            {
                Console.WriteLine($"Added {dir} to your user PATH. Open a new terminal, then run: snow");
                return 0;
            }
        }
        else if (!OnPath(Environment.GetEnvironmentVariable("PATH"), dir))
        {
            Console.WriteLine($"{dir} isn't on your PATH yet. Log out and back in (your ~/.profile adds it once it exists),");
            Console.WriteLine("or add this to ~/.bashrc: export PATH=\"$HOME/.local/bin:$PATH\"");
            return 0;
        }
        Console.WriteLine("Run it from any terminal: snow");
        return 0;
    }

    private static async Task<bool> InstallAppAsync(string cliExe)
    {
        var target = SelfUpdate.InstalledAppPath;
        var here = Path.GetDirectoryName(cliExe)!;
        var local = new[] { Path.GetFileName(target), SelfUpdate.AppAssetName }
            .Select(name => Path.Combine(here, name))
            .FirstOrDefault(File.Exists);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (local is not null && string.Equals(Path.GetFullPath(local), target, comparison)) return true;
        if (local is not null)
        {
            try { SelfUpdate.InstallLocalFile(local, target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Could not install the app to {target} (is it still running?): {ex.Message}");
                return false;
            }
            Console.WriteLine($"Installed {target}.");
            return true;
        }
        SnowRelease? release;
        try { release = await SelfUpdate.ThisVersionAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Couldn't find Snow {SelfUpdate.CurrentText}'s app to download: {ex.Message}");
            return false;
        }
        if (release is null)
        {
            Console.Error.WriteLine($"Snow {SelfUpdate.CurrentText} has no release to take the app from.");
            return false;
        }
        if (!await SelfUpdate.InstallAppAsync(release, ConsoleReporter.Instance)) return false;
        Console.WriteLine($"Installed {target}.");
        return true;
    }

    internal static int Version()
    {
        Console.WriteLine($"Snow {SelfUpdate.CurrentText}");
        return 0;
    }
}
