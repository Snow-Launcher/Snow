using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Snow.Core.Platform;

public readonly record struct RegistryKeyValues(string Key, IReadOnlyDictionary<string, string> Values);

public interface IMachineRegistry
{
    IReadOnlyList<string> GetStrings(string key, string name);

    string? QueryLive(string key, string name);

    IReadOnlyList<RegistryKeyValues> SubKeys(string parentKey);

    IReadOnlyList<RegistryKeyValues> KeyTree(string key);

    bool SetValue(string key, string name, string value);

    bool SetUserValue(string key, string name, string value);

    bool DeleteKey(string key);
}

public static class MachineRegistry
{
    public static IMachineRegistry Create(IWineEnvironment wine) =>
        wine.IsNeeded ? new WineMachineRegistry()
        : OperatingSystem.IsWindows() ? new WindowsMachineRegistry()
        : throw new PlatformNotSupportedException("No registry: neither Windows nor Wine.");
}

public sealed class WineMachineRegistry : IMachineRegistry
{
    public IReadOnlyList<string> GetStrings(string key, string name) =>
        WineRegistry.GetMachineString(key, name) is { } value ? new[] { value } : Array.Empty<string>();

    public string? QueryLive(string key, string name) => Wine.RegQuery(key, name);

    public IReadOnlyList<RegistryKeyValues> SubKeys(string parentKey) =>
        WineRegistry.LiveSubKeys(parentKey).Select(k => new RegistryKeyValues(k.Key, k.Values)).ToList();

    public IReadOnlyList<RegistryKeyValues> KeyTree(string key) =>
        WineRegistry.LiveTree(key).Select(k => new RegistryKeyValues(k.Key, k.Values)).ToList();

    public bool SetValue(string key, string name, string value) => Wine.RegAdd(key, name, value);

    public bool SetUserValue(string key, string name, string value) => Wine.RegAdd(key, name, value, hive: "HKCU");

    public bool DeleteKey(string key) =>
        WineRegistry.ExistingKeys(key, "x").All(k => Wine.RegDeleteKey(k.Key) || !Wine.RegKeyExists(k.Key));
}

[SupportedOSPlatform("windows")]
public sealed class WindowsMachineRegistry : IMachineRegistry
{
    private static readonly RegistryView[] Views = { RegistryView.Registry64, RegistryView.Registry32 };

    public IReadOnlyList<string> GetStrings(string key, string name)
    {
        var result = new List<string>();
        foreach (var view in Views)
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var k = root.OpenSubKey(key);
            if (k?.GetValue(name) is string value) result.Add(value);
        }
        return result;
    }

    public string? QueryLive(string key, string name) => GetStrings(key, name) is [var first, ..] ? first : null;

    public IReadOnlyList<RegistryKeyValues> SubKeys(string parentKey)
    {
        var result = new List<RegistryKeyValues>();
        foreach (var view in Views)
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var parent = root.OpenSubKey(parentKey);
            if (parent is null) continue;
            foreach (var name in parent.GetSubKeyNames())
            {
                using var sub = parent.OpenSubKey(name);
                if (sub is null) continue;
                var path = (view == RegistryView.Registry32 && parentKey.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase)
                    ? @"SOFTWARE\Wow6432Node\" + parentKey[9..] : parentKey) + @"\" + name;
                result.Add(new RegistryKeyValues(path, StringValues(sub)));
            }
        }
        return result;
    }

    public IReadOnlyList<RegistryKeyValues> KeyTree(string key)
    {
        var result = new List<RegistryKeyValues>();
        foreach (var view in Views)
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            void Walk(string path)
            {
                using var k = root.OpenSubKey(path);
                if (k is null) return;
                result.Add(new RegistryKeyValues(path, StringValues(k)));
                foreach (var sub in k.GetSubKeyNames()) Walk(path + @"\" + sub);
            }
            Walk(key);
        }
        return result;
    }

    public bool SetValue(string key, string name, string value)
    {
        try
        {
            foreach (var view in Views)
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var k = root.OpenSubKey(key, writable: true);
                k?.SetValue(name, value);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    public bool SetUserValue(string key, string name, string value)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue(name, value);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return false; }
    }

    public bool DeleteKey(string key)
    {
        try
        {
            foreach (var view in Views)
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                root.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static Dictionary<string, string> StringValues(RegistryKey key) =>
        key.GetValueNames().Where(v => key.GetValue(v) is string)
            .ToDictionary(v => v, v => (string)key.GetValue(v)!, StringComparer.OrdinalIgnoreCase);
}
