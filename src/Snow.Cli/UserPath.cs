using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Snow.Cli;

internal static class UserPath
{
    private const string EnvironmentKey = "Environment";
    private const string ValueName = "Path";
    private const int HwndBroadcast = 0xffff;
    private const int WmSettingChange = 0x001A;
    private const int SmtoAbortIfHung = 0x0002;

    internal static bool Contains(string? path, string dir, Func<string, string> expand) =>
        Entries(path).Any(entry => Matches(entry, dir, expand));

    internal static string? WithDir(string? path, string dir, Func<string, string> expand)
    {
        if (Contains(path, dir, expand)) return null;
        var current = (path ?? "").TrimEnd(';');
        return current.Length == 0 ? dir : current + ";" + dir;
    }

    internal static string? WithoutDir(string? path, string dir, Func<string, string> expand)
    {
        var parts = Entries(path);
        var kept = parts.Where(entry => !Matches(entry, dir, expand)).ToArray();
        return kept.Length == parts.Length ? null : string.Join(';', kept);
    }

    private static string[] Entries(string? path) => (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);

    private static bool Matches(string entry, string dir, Func<string, string> expand) =>
        string.Equals(expand(entry.Trim()).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    internal static bool Add(string dir) => Change(path => WithDir(path, dir, Environment.ExpandEnvironmentVariables));

    [SupportedOSPlatform("windows")]
    internal static bool Remove(string dir) => Change(path => WithoutDir(path, dir, Environment.ExpandEnvironmentVariables));

    [SupportedOSPlatform("windows")]
    private static bool Change(Func<string?, string?> change)
    {
        using var key = Registry.CurrentUser.CreateSubKey(EnvironmentKey, writable: true);
        var current = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        if (change(current) is not { } next) return false;
        var kind = current is null ? RegistryValueKind.ExpandString : key.GetValueKind(ValueName);
        if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) kind = RegistryValueKind.ExpandString;
        key.SetValue(ValueName, next, kind);
        SendMessageTimeout(new IntPtr(HwndBroadcast), WmSettingChange, IntPtr.Zero, EnvironmentKey, SmtoAbortIfHung, 5000, out _);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);
}
