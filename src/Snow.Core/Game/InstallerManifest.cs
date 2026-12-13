using System.Xml;
using System.Xml.Linq;

namespace Snow.Core.Game;

public enum InstallerManifestFormat { Dip, Legacy }

public sealed record ManifestLauncher(
    string FilePath,
    string Parameters,
    bool Trial,
    bool ExecuteElevated,
    bool Requires64BitOs,
    bool Hidden,
    string ContentId);

public sealed record ManifestTouchup(string FilePath, string Parameters, string UpdateParameters, string RepairParameters);

public sealed class InstallerManifest
{
    public const string RelativePath = "__Installer/installerdata.xml";

    private readonly Dictionary<string, string> _featureFlags;
    private readonly Lazy<List<System.Text.RegularExpressions.Regex>> _keepWhenPatching;
    private readonly Lazy<List<System.Text.RegularExpressions.Regex>> _deleteWhenPatching;

    private InstallerManifest(XDocument document)
    {
        var root = document.Root ?? throw new XmlException("The installer data has no root element.");
        Format = root.Name.LocalName == "DiPManifest" ? InstallerManifestFormat.Dip : InstallerManifestFormat.Legacy;
        ManifestVersion = (string?)(Format == InstallerManifestFormat.Dip ? root.Attribute("version") : root.Attribute("manifestVersion")) ?? "";
        GameVersion = NullIfBlank(Format == InstallerManifestFormat.Dip
            ? (string?)Named(root, "gameVersion").FirstOrDefault()?.Attribute("version")
            : (string?)root.Attribute("gameVersion") ?? (string?)Named(root, "gameVersion").FirstOrDefault()?.Attribute("version"));
        ContentIds = Named(root, "contentIDs").SelectMany(e => Children(e, "contentID")).Select(e => e.Value.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _featureFlags = Named(root, "featureFlags").SelectMany(e => e.Attributes())
            .GroupBy(a => a.Name.LocalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.OrdinalIgnoreCase);
        Launchers = Named(root, "runtime").SelectMany(r => Children(r, "launcher")).Select(ReadLauncher)
            .Where(l => l.FilePath.Length > 0).ToList();
        RegistryKeys = Named(root, "runtime").SelectMany(r => Children(r, "launcher"))
            .Select(l => WithoutWowNode(InstallCheckOverride.Parse(Text(l, "filePath")).RegistryKey))
            .Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Touchup = ReadTouchup(root);
        var listed = Named(root, "locales").FirstOrDefault()?.Value;
        Locales = (!string.IsNullOrWhiteSpace(listed)
                ? listed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : Named(root, "localeInfo").Select(e => (string?)e.Attribute("locale") ?? ""))
            .Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        KeepWhenPatching = PatchingRule(root, "ignore");
        _keepWhenPatching = new Lazy<List<System.Text.RegularExpressions.Regex>>(() => KeepWhenPatching.Select(ManifestPathPattern.ToRegex).ToList());
        DeleteWhenPatching = PatchingRule(root, "delete");
        _deleteWhenPatching = new Lazy<List<System.Text.RegularExpressions.Regex>>(() => DeleteWhenPatching.Select(ManifestPathPattern.ToRegex).ToList());
        UninstallRegistryPath = NullIfBlank(Named(root, "uninstall").SelectMany(u => Children(u, "path")).FirstOrDefault()?.Value);
    }

    public InstallerManifestFormat Format { get; }

    public string ManifestVersion { get; }

    public string? GameVersion { get; }

    public IReadOnlyList<string> ContentIds { get; }

    public IReadOnlyList<ManifestLauncher> Launchers { get; }

    public IReadOnlyList<string> RegistryKeys { get; }

    public ManifestTouchup? Touchup { get; }

    public IReadOnlyList<string> Locales { get; }

    public IReadOnlyList<string> KeepWhenPatching { get; }

    public IReadOnlyList<string> DeleteWhenPatching { get; }

    public string? UninstallRegistryPath { get; }

    public bool IsFor(GameProfile profile) =>
        new[] { profile.RegistryKey, profile.RegistryKeyFallback }.Any(k => RegistryKeys.Contains(WithoutWowNode(k), StringComparer.OrdinalIgnoreCase))
        || ContentIds.Contains(profile.ContentId, StringComparer.OrdinalIgnoreCase);

    private static string WithoutWowNode(string key) => key.Replace(@"\Wow6432Node\", @"\", StringComparison.OrdinalIgnoreCase);

    public bool IsKeptWhenPatching(string path)
    {
        var normalized = ManifestPathPattern.Normalize(path);
        return _keepWhenPatching.Value.Any(r => r.IsMatch(normalized));
    }

    public bool IsDeletedWhenPatching(string path)
    {
        var normalized = ManifestPathPattern.Normalize(path);
        for (var at = normalized.Length; at > 0; at = normalized.LastIndexOf('/', at - 1))
        {
            var candidate = normalized[..at];
            if (_deleteWhenPatching.Value.Any(r => r.IsMatch(candidate))) return true;
        }
        return false;
    }

    public string? VersionForUpdateCheck =>
        (UseGameVersionFromManifest ?? Format == InstallerManifestFormat.Dip) ? GameVersion : null;

    public bool? UseGameVersionFromManifest => Flag("useGameVersionFromManifest");

    public bool ForceTouchupAfterUpdate => Flag("forceTouchupInstallerAfterUpdate") ?? false;

    public bool LanguageChangeSupported => Flag("languageChangeSupportEnabled") ?? true;

    public bool? Flag(string name) =>
        _featureFlags.TryGetValue(name, out var value) || _featureFlags.TryGetValue(name + "Enabled", out value) ? ParseBool(value) : null;

    public static InstallerManifest Parse(XDocument document) => new(document);

    public static InstallerManifest Parse(string xml) => new(XDocument.Parse(xml));

    public static InstallerManifest? Load(string installDir) => TryLoad(installDir, out var manifest, out _) ? manifest : null;

    public static bool TryLoad(string installDir, out InstallerManifest? manifest, out string? problem) =>
        TryLoadFile(Snow.Core.Platform.HostPath.Combine(installDir, RelativePath), out manifest, out problem);

    public static bool TryLoadFile(string file, out InstallerManifest? manifest, out string? problem)
    {
        manifest = null;
        if (!File.Exists(file)) { problem = $"{file} is missing."; return false; }
        try
        {
            manifest = new InstallerManifest(XDocument.Load(file));
            problem = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            problem = $"{file} could not be read: {ex.Message}";
            return false;
        }
    }

    public static bool IsInstallerProgram(string relativePath, ManifestTouchup? touchup = null)
    {
        var path = relativePath.Replace('\\', '/').TrimStart('/');
        var name = Path.GetFileName(path);
        if (path.Split('/').Any(s => s.Equals("__Installer", StringComparison.OrdinalIgnoreCase))) return true;
        if (name.Equals("touchup.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("EASetup.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Cleanup.exe", StringComparison.OrdinalIgnoreCase)) return true;
        return touchup is not null && touchup.FilePath.Replace('\\', '/').TrimStart('/').Equals(path, StringComparison.OrdinalIgnoreCase);
    }

    public static string WithoutInstallRoot(string path)
    {
        path = path.Trim();
        if (!path.StartsWith('[')) return path;
        var end = path.IndexOf(']', StringComparison.Ordinal);
        return end < 0 ? path : path[(end + 1)..].TrimStart('\\', '/', ' ');
    }

    private static ManifestLauncher ReadLauncher(XElement launcher) => new(
        FilePath: WithoutInstallRoot(Text(launcher, "filePath")),
        Parameters: Text(launcher, "parameters"),
        Trial: ParseBool(Text(launcher, "trial")) ?? false,
        ExecuteElevated: ParseBool(Text(launcher, "executeElevated")) ?? false,
        Requires64BitOs: ParseBool(Text(launcher, "requires64BitOS")) ?? false,
        Hidden: ParseBool(Text(launcher, "hidden")) ?? false,
        ContentId: Text(launcher, "contentID"));

    private static ManifestTouchup? ReadTouchup(XElement root)
    {
        var element = Children(root, "executable").FirstOrDefault()
                      ?? Named(root, "touchup").FirstOrDefault(e => Children(e, "filePath").Any());
        if (element is null) return null;
        var filePath = Text(element, "filePath");
        if (filePath.Length == 0) return null;
        var parameters = Text(element, "parameters");
        var update = Text(element, "updateParameters");
        var repair = Text(element, "repairParameters");
        return new ManifestTouchup(filePath, parameters, update.Length > 0 ? update : parameters, repair.Length > 0 ? repair : parameters);
    }

    private static List<string> PatchingRule(XElement root, string rule)
    {
        var holders = Named(root, "patching").Concat(Named(root, "metadata"));
        return holders.SelectMany(h => Children(h, rule)).Select(e => e.Value.Trim()).Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<XElement> Named(XElement root, string name) => root.DescendantsAndSelf().Where(e => e.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement parent, string name) => parent.Elements().Where(e => e.Name.LocalName == name);

    private static string Text(XElement parent, string name) => Children(parent, name).FirstOrDefault()?.Value.Trim() ?? "";

    private static bool? ParseBool(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "yes" => true,
        "0" or "false" or "no" => false,
        _ => null,
    };

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
