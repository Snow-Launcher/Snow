using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Snow.Content.Install;

public sealed class LocaleFilter
{
    private readonly Dictionary<string, List<Regex>> _includes;
    private readonly Dictionary<string, List<Regex>> _excludes;

    private LocaleFilter(Dictionary<string, List<Regex>> includes, Dictionary<string, List<Regex>> excludes)
    {
        _includes = includes;
        _excludes = excludes;
    }

    public const string InstallerDataPath = "__Installer/installerdata.xml";

    public IReadOnlyCollection<string> Locales => _includes.Keys.Concat(_excludes.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public bool CanFilter => _includes.Count > 0 || _excludes.Count > 0;

    public static LocaleFilter Parse(XDocument installerData)
    {
        var includes = new Dictionary<string, List<Regex>>(StringComparer.OrdinalIgnoreCase);
        var excludes = new Dictionary<string, List<Regex>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in installerData.Descendants().Where(e => e.Name.LocalName == "includes" && e.Parent?.Name.LocalName == "localeFilters"))
            Add(includes, (string?)group.Attribute("locale"), group.Elements().Where(e => e.Name.LocalName == "include"));
        foreach (var info in installerData.Descendants().Where(e => e.Name.LocalName == "localeInfo"))
            Add(excludes, (string?)info.Attribute("locale"), info.Elements().Where(e => e.Name.LocalName == "exclude"));
        return new LocaleFilter(includes, excludes);
    }

    public static LocaleFilter? Load(string installerDataFile)
    {
        try { return File.Exists(installerDataFile) ? Parse(XDocument.Load(installerDataFile)) : null; }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { return null; }
    }

    private static void Add(Dictionary<string, List<Regex>> map, string? locale, IEnumerable<XElement> patterns)
    {
        if (string.IsNullOrWhiteSpace(locale)) return;
        var list = patterns.Select(p => p.Value.Trim()).Where(p => p.Length > 0).Select(ToRegex).ToList();
        if (list.Count == 0) return;
        if (!map.TryGetValue(locale, out var existing)) map[locale] = existing = new List<Regex>();
        existing.AddRange(list);
    }

    private static Regex ToRegex(string pattern) => Snow.Core.Game.ManifestPathPattern.ToRegex(pattern);

    public bool Keep(string path, IReadOnlyCollection<string> locales)
    {
        path = path.Replace('\\', '/').TrimStart('/');
        if (_includes.Count > 0)
        {
            var owners = _includes.Where(kv => kv.Value.Any(r => r.IsMatch(path))).Select(kv => kv.Key).ToList();
            if (owners.Count > 0 && !owners.Any(o => locales.Contains(o, StringComparer.OrdinalIgnoreCase))) return false;
        }
        if (_excludes.Count > 0)
        {
            var chosen = locales.Where(l => _excludes.ContainsKey(l)).ToList();
            if (chosen.Count > 0 && chosen.All(l => _excludes[l].Any(r => r.IsMatch(path)))) return false;
        }
        return true;
    }

    public bool IsLanguageFile(string path) => Locales.Any(l => !Keep(path, new[] { l }));
}
