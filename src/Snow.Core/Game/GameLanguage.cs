using System.Xml.Linq;
using Snow.Core.Platform;

namespace Snow.Core.Game;

public static class GameLanguage
{
    private const string ValueName = "Locale";

    public static string SystemLocale()
    {
        var culture = CultureInfo.CurrentUICulture;
        if (culture.Equals(CultureInfo.InvariantCulture)) return "en_US";
        if (culture.IsNeutralCulture)
        {
            try { culture = CultureInfo.CreateSpecificCulture(culture.Name); }
            catch (CultureNotFoundException) { return "en_US"; }
        }
        return Normalize(culture.Name) ?? "en_US";
    }

    public static string DisplayName(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale.Replace('_', '-')).EnglishName; }
        catch (CultureNotFoundException) { return locale; }
    }

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var parts = input.Trim().Replace('-', '_').Split('_');
        if (parts.Length == 2 && parts[0].Length is 2 or 3 && parts[1].Length == 2 && parts.All(p => p.All(char.IsAsciiLetter)))
            return $"{parts[0].ToLowerInvariant()}_{parts[1].ToUpperInvariant()}";
        if (parts.Length == 1 && parts[0].Length is 2 or 3 && parts[0].All(char.IsAsciiLetter))
        {
            try { return Normalize(CultureInfo.CreateSpecificCulture(parts[0]).Name); }
            catch (CultureNotFoundException) { return null; }
        }
        return null;
    }

    public static IReadOnlyList<string> Available(string installDir)
    {
        var file = Path.Combine(installDir, "__Installer", "installerdata.xml");
        if (!File.Exists(file)) return Array.Empty<string>();
        try { return Available(XDocument.Load(file)); }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    internal static IReadOnlyList<string> Available(XDocument installerData) =>
        InstallerManifest.Parse(installerData).Locales.Select(Normalize).OfType<string>().Distinct().ToList();

    private const string InstalledFile = "snow-languages.txt";

    public static IReadOnlyList<string> Installed(string installDir)
    {
        var file = Path.Combine(installDir, "__Installer", InstalledFile);
        try
        {
            if (File.Exists(file))
                return File.ReadAllLines(file).Select(Normalize).OfType<string>().Distinct().ToList();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Available(installDir);
    }

    public static bool IsRecorded(string installDir) => File.Exists(Path.Combine(installDir, "__Installer", InstalledFile));

    public static bool RecordInstalled(string installDir, IEnumerable<string>? locales)
    {
        var file = Path.Combine(installDir, "__Installer", InstalledFile);
        try
        {
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            if (locales is null) { File.Delete(file); return true; }
            Snow.Core.IO.AtomicFile.WriteAllLines(file, locales.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string Choose(string wanted, IReadOnlyList<string> available)
    {
        if (available.Count == 0) return wanted;
        if (available.FirstOrDefault(a => a.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var language = wanted.Split('_')[0];
        if (available.FirstOrDefault(a => a.StartsWith(language + "_", StringComparison.OrdinalIgnoreCase)) is { } sameLanguage) return sameLanguage;
        return available.FirstOrDefault(a => a == "en_US") ?? available[0];
    }

    public static string? Current(GameProfile profile)
    {
        var keys = new[] { profile.RegistryKey, profile.RegistryKeyFallback }.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (Wine.IsNeeded)
            return keys.SelectMany(k => WineRegistry.ExistingKeys(k, ValueName)).Select(k => Normalize(k.Value)).OfType<string>().FirstOrDefault();
        return OperatingSystem.IsWindows() ? CurrentOnWindows(keys) : null;
    }

    public static bool Set(GameProfile profile, string locale)
    {
        var keys = new[] { profile.RegistryKey, profile.RegistryKeyFallback }.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (Wine.IsNeeded)
        {
            var ok = true;
            foreach (var (key, current) in keys.SelectMany(k => WineRegistry.ExistingKeys(k, ValueName)).DistinctBy(k => k.Key.ToUpperInvariant()))
                if (current != locale) ok &= Wine.RegAdd(key, ValueName, locale);
            return ok;
        }
        return OperatingSystem.IsWindows() && SetOnWindows(keys, locale);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool SetOnWindows(IReadOnlyList<string> keys, string locale)
    {
        var denied = new List<(string Path, Microsoft.Win32.RegistryView View)>();
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
            foreach (var path in keys)
            {
                try
                {
                    using var read = root.OpenSubKey(path);
                    if (read is null || read.GetValue(ValueName) as string == locale) continue;
                    using var write = root.OpenSubKey(path, writable: true);
                    write?.SetValue(ValueName, locale);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { denied.Add((path, view)); }
            }
        }
        if (denied.Count == 0) return true;

        var commands = denied.Select(d => $"reg add \"HKLM\\{d.Path}\" /v {ValueName} /t REG_SZ /d {locale} /f /reg:{(d.View == Microsoft.Win32.RegistryView.Registry64 ? 64 : 32)}");
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + string.Join(" && ", commands))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        };
        try
        {
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) return false;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? CurrentOnWindows(IEnumerable<string> keys)
    {
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
            foreach (var path in keys)
            {
                try
                {
                    using var key = root.OpenSubKey(path);
                    if (Normalize(key?.GetValue(ValueName) as string) is { } locale) return locale;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            }
        }
        return null;
    }
}
