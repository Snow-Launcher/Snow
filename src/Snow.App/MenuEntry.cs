using System.Diagnostics;

namespace Snow.App;

public static class MenuEntry
{
    private const string LinuxName = "snow-launcher.desktop";

    private static string LinuxApps => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "applications");
    private static string LinuxIcon => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "icons", "hicolor", "256x256", "apps", "snow-launcher.png");
    private static string WindowsShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Snow.lnk");

    public static bool Create(string exe)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return CreateWindows(exe);
            if (!OperatingSystem.IsLinux()) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(LinuxIcon)!);
            using (var icon = typeof(MenuEntry).Assembly.GetManifestResourceStream("Snow.App.logo.png"))
            using (var file = File.Create(LinuxIcon))
                icon?.CopyTo(file);
            Directory.CreateDirectory(LinuxApps);
            File.WriteAllText(Path.Combine(LinuxApps, LinuxName),
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=Snow\n" +
                "Comment=Your EA games without the EA app\n" +
                LinuxLaunch(exe) +
                $"Icon={LinuxIcon}\n" +
                "Categories=Game;\n" +
                "StartupNotify=false\n");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string? GuiNextTo(string exe) =>
        Path.Combine(Path.GetDirectoryName(exe)!, OperatingSystem.IsWindows() ? "snow-app.exe" : "snow-app") is var gui && File.Exists(gui) ? gui : null;

    private static string LinuxLaunch(string exe)
    {
        return GuiNextTo(exe) is { } gui
            ? $"Exec={Snow.Core.Platform.DesktopExec.For(gui)}\nTerminal=false\n"
            : $"Exec={Snow.Core.Platform.DesktopExec.For(exe)} serve\nTerminal=true\n";
    }

    public static bool Remove()
    {
        var removed = false;
        foreach (var file in OperatingSystem.IsWindows() ? new[] { WindowsShortcut } : new[] { Path.Combine(LinuxApps, LinuxName), LinuxIcon })
        {
            try { if (File.Exists(file)) { File.Delete(file); removed = true; } }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }

    public static bool Start()
    {
        try
        {
            var start = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(WindowsShortcut) { UseShellExecute = true }
                : new ProcessStartInfo("gtk-launch", LinuxName) { UseShellExecute = false };
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool CreateWindows(string exe)
    {
        const string script = """
            $s = (New-Object -ComObject WScript.Shell).CreateShortcut($env:SNOW_LNK)
            $s.TargetPath = $env:SNOW_EXE; $s.Arguments = $env:SNOW_ARGS; $s.WorkingDirectory = Split-Path $env:SNOW_EXE
            $s.Description = 'Your EA games without the EA app'; $s.IconLocation = "$env:SNOW_EXE,0"; $s.Save()
            """;
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) start.ArgumentList.Add(a);
        start.Environment["SNOW_LNK"] = WindowsShortcut;
        var gui = GuiNextTo(exe);
        start.Environment["SNOW_EXE"] = gui ?? exe;
        start.Environment["SNOW_ARGS"] = gui is null ? "serve" : "";
        using var p = Process.Start(start);
        if (p is null || !p.WaitForExit(20000)) return false;
        if (p.ExitCode != 0 || !File.Exists(WindowsShortcut)) return false;
        WindowsAppId.Stamp(WindowsShortcut);
        return true;
    }

    public static bool HasAppId => OperatingSystem.IsWindows() && WindowsAppId.IsStamped(WindowsShortcut);

    public static void EnsureAppId()
    {
        if (OperatingSystem.IsWindows() && File.Exists(WindowsShortcut) && !WindowsAppId.IsStamped(WindowsShortcut))
            WindowsAppId.Stamp(WindowsShortcut);
    }
}
