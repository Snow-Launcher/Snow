using System.Runtime.Versioning;

namespace Snow.Core.Platform;

public static class DiscordLaunchScheme
{
    private const string Prefix = "discord-";

    public static string SchemeFor(string appId) => Prefix + appId;

    public static bool IsLink(string arg) =>
        arg.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && arg.IndexOf(':', StringComparison.Ordinal) is var colon and > 8 &&
        arg[Prefix.Length..colon].All(char.IsAsciiDigit);

    public static SchemeRegistration Register(string appId, string appPath)
    {
        var scheme = SchemeFor(appId);
        if (OperatingSystem.IsWindows())
        {
            if (WindowsHandler(scheme) is { } other && !other.Contains(appPath, StringComparison.OrdinalIgnoreCase) && File.Exists(ExeOf(other)))
                return new SchemeRegistration(scheme, $"{scheme}:// already opens {ExeOf(other)}; Snow leaves it.");
            RegisterWindows(scheme, appPath);
            return SchemeRegistration.Done(scheme);
        }
        if (OperatingSystem.IsLinux()) return LinuxUrlHandler.Register($"snow-{scheme}.desktop", "Snow (Discord join)", appPath, scheme);
        return SchemeRegistration.Done(scheme);
    }

    public static int UnregisterAll(string appPath)
    {
        var removed = 0;
        if (OperatingSystem.IsWindows())
        {
            using var classes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
            if (classes is null) return 0;
            foreach (var name in classes.GetSubKeyNames().Where(n => IsLink(n + ":")))
                if (WindowsHandler(name) is { } command && command.Contains(appPath, StringComparison.OrdinalIgnoreCase))
                {
                    classes.DeleteSubKeyTree(name);
                    removed++;
                }
            return removed;
        }
        if (!OperatingSystem.IsLinux()) return 0;
        var apps = LinuxUrlHandler.ApplicationsDir;
        if (!Directory.Exists(apps)) return 0;
        foreach (var file in Directory.EnumerateFiles(apps, $"snow-{Prefix}*.desktop"))
        {
            var scheme = Path.GetFileNameWithoutExtension(file)["snow-".Length..];
            if (LinuxUrlHandler.Remove(Path.GetFileName(file), scheme)) removed++;
        }
        return removed;
    }

    [SupportedOSPlatform("windows")]
    private static string? WindowsHandler(string scheme)
    {
        using var command = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\Classes\{scheme}\shell\open\command");
        return command?.GetValue(null) as string;
    }

    private static string ExeOf(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.StartsWith('"') && trimmed.IndexOf('"', 1) is var end and > 0) return trimmed[1..end];
        return trimmed.Split(' ', 2)[0];
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows(string scheme, string appPath)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
        key.SetValue(null, $"URL:Run game {scheme[Prefix.Length..]} protocol");
        key.SetValue("URL Protocol", "");
        using var icon = key.CreateSubKey("DefaultIcon");
        icon.SetValue(null, $"\"{appPath}\",0");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, $"\"{appPath}\" \"%1\"");
    }
}
