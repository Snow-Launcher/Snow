using System.Text.Json;
using Microsoft.Win32;
using Snow.Core.Platform;

namespace Snow.LocalServer;

public sealed class EaClientRedirect : IDisposable
{
    private static readonly string[] ClientPathKeys =
    {
        @"SOFTWARE\WOW6432Node\Origin",
    };
    private const string EaDesktopKey = @"SOFTWARE\Electronic Arts\EA Desktop";

    private static string BackupFile => Wine.IsNeeded
        ? Path.Combine(Wine.Prefix, ".snow-ea-client-backup.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "ea-client-backup.json");

    public static bool HasLeftover => File.Exists(BackupFile);

    public static bool IsApplied => ClientPathKeys.All(key =>
        string.Equals(ReadValue(key, "ClientPath"), NoOpExe, StringComparison.OrdinalIgnoreCase));

    private Dictionary<string, string?>? _backup;

    public static string NoOpExe => Wine.IsNeeded
        ? @"C:\windows\system32\conhost.exe"
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sdiagnhost.exe");

    private static readonly string[] StubExeNames = ["conhost.exe", "sdiagnhost.exe"];

    public bool Apply(out string message)
    {
        message = "";
        try
        {
            if (Wine.IsNeeded)
            {
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolderOption.Create), "Snow", "ea-client-backup.json")); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            var backup = LoadBackup() ?? new Dictionary<string, string?>();
            var stubs = ClientPathKeys.Select(key => (SubKey: key, Name: "ClientPath", Value: NoOpExe))
                .Append((SubKey: EaDesktopKey, Name: "InstallSuccessful", Value: "true")).ToList();
            foreach (var stub in stubs)
            {
                var id = stub.SubKey + "|" + stub.Name;
                if (!backup.ContainsKey(id)) backup[id] = Original(ReadValue(stub.SubKey, stub.Name), stub.Value);
            }
            if (SaveBackup(backup) is { } saveFailure)
            {
                message = $"could not save the original EA client registry values to {BackupFile} ({saveFailure}); nothing was stubbed.";
                return false;
            }
            _backup = backup;
            foreach (var stub in stubs) WriteValue(stub.SubKey, stub.Name, stub.Value);
            message = $"{backup.Count} registry value(s) stubbed (originals saved; restored on exit).";
            return true;
        }
        catch (UnauthorizedAccessException) { message = "needs administrator (writes HKLM); run elevated."; return false; }
        catch (Exception ex) { message = ex.Message; return false; }
    }

    private static string? ReadValue(string subKey, string name)
    {
        if (Wine.IsNeeded) return WineRegistry.GetMachineString(subKey, name);
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.LocalMachine.OpenSubKey(subKey);
        return key?.GetValue(name) as string;
    }

    private static void WriteValue(string subKey, string name, string value)
    {
        if (Wine.IsNeeded)
        {
            if (!Wine.RegAdd(subKey, name, value)) throw new InvalidOperationException($"wine reg add {subKey} failed.");
            return;
        }
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.LocalMachine.CreateSubKey(subKey, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    private static string? Original(string? current, string stubValue) =>
        string.Equals(current, stubValue, StringComparison.OrdinalIgnoreCase) || IsStubExe(current) ? null : current;

    private static bool IsStubExe(string? path) =>
        path is not null && StubExeNames.Any(n => path.EndsWith(@"\system32\" + n, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        var backup = _backup ?? LoadBackup();
        if (backup is null) return;
        if (Restore(backup))
        {
            try { File.Delete(BackupFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _backup = null;
    }

    private static bool Restore(Dictionary<string, string?> backup)
    {
        var ok = true;
        foreach (var (id, value) in backup)
        {
            var sep = id.LastIndexOf('|');
            if (sep <= 0) continue;
            var subKey = id[..sep];
            var name = id[(sep + 1)..];
            if (Wine.IsNeeded)
            {
                ok &= value is not null ? Wine.RegAdd(subKey, name, value) : Wine.RegDeleteIfPresent(subKey, name);
                continue;
            }
            if (!OperatingSystem.IsWindows()) continue;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(subKey, writable: true);
                if (key is null) continue;
                if (value is not null) key.SetValue(name, value);
                else key.DeleteValue(name, throwOnMissingValue: false);
            }
            catch { ok = false; }
        }
        return ok;
    }

    private static Dictionary<string, string?>? LoadBackup()
    {
        try
        {
            if (!File.Exists(BackupFile)) return null;
            var saved = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(BackupFile));
            return saved is null ? null : RestorableEntries(saved, NoOpExe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }

    private static readonly string[] BackedUpIds =
        ClientPathKeys.Select(key => key + "|ClientPath").Append(EaDesktopKey + "|InstallSuccessful").ToArray();

    internal static Dictionary<string, string?> RestorableEntries(IEnumerable<KeyValuePair<string, string?>> saved, string noOpExe)
    {
        var entries = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (id, value) in saved)
        {
            var known = BackedUpIds.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
            if (known is null || entries.ContainsKey(known)) continue;
            entries[known] = known.EndsWith("|ClientPath", StringComparison.Ordinal)
                ? IsClientExePath(value) ? Original(value, noOpExe) : null
                : IsInstallFlag(value) ? value : null;
        }
        return entries;
    }

    private static bool IsInstallFlag(string? value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);

    private static bool IsClientExePath(string? path) =>
        path is not null && path.Length > 7 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && path.IndexOf(':', 2) < 0
        && !path.Any(c => char.IsControl(c) || c is '"' or '|' or '<' or '>' or '*' or '?');

    private static string? SaveBackup(Dictionary<string, string?> backup)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BackupFile)!);
            Snow.Core.IO.AtomicFile.WriteAllText(BackupFile, JsonSerializer.Serialize(backup));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
