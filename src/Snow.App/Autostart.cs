using Microsoft.Win32;

namespace Snow.App;

public static class Autostart
{
    private const string Name = "Snow";

    private static string DesktopFile => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config
            ? config
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "autostart", "snow.desktop");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            if (OperatingSystem.IsWindows())
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key?.GetValue(Name) is not null;
            return File.Exists(DesktopFile);
        }
    }

    public static void Set(bool enabled, string appPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Name, $"\"{appPath}\" --tray");
            else key.DeleteValue(Name, throwOnMissingValue: false);
            return;
        }
        if (!enabled) { File.Delete(DesktopFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(DesktopFile)!);
        File.WriteAllText(DesktopFile, string.Join('\n',
            "[Desktop Entry]",
            "Type=Application",
            "Name=Snow",
            "Comment=EA games without the EA app",
            $"Exec={Snow.Core.Platform.DesktopExec.For(appPath)} --tray",
            "Terminal=false",
            "X-GNOME-Autostart-enabled=true",
            ""));
    }

    public static bool ApplyDefault(ISettingsStore store, string? appPath, Action<bool, string>? set = null)
    {
        var settings = store.Load();
        if (!settings.StartAtLogin || settings.StartAtLoginApplied || appPath is null) return false;
        try
        {
            (set ?? Set)(true, appPath);
            store.Update(s => s with { StartAtLoginApplied = true });
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
