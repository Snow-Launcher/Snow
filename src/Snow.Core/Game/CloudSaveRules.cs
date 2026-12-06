using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Snow.Core.Game;

public sealed class CloudSaveRules
{
    public sealed record Rule(bool Include, string Pattern);

    public IReadOnlyList<Rule> Rules { get; }

    private CloudSaveRules(IReadOnlyList<Rule> rules) => Rules = rules;

    public bool IsEmpty => !Rules.Any(r => r.Include && HasRoot(r.Pattern));

    public static CloudSaveRules Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return new CloudSaveRules(Array.Empty<Rule>());
        try
        {
            var rules = XDocument.Parse(xml).Root!.Elements()
                .Where(e => e.Name.LocalName is "include" or "exclude" && !string.IsNullOrWhiteSpace(e.Value))
                .Select((e, index) => (Order: int.TryParse((string?)e.Attribute("order"), out var o) ? o : int.MaxValue, Index: index,
                    Rule: new Rule(e.Name.LocalName == "include", Normalize(e.Value))))
                .OrderBy(r => r.Order).ThenBy(r => r.Index)
                .Select(r => r.Rule)
                .ToList();
            return new CloudSaveRules(rules);
        }
        catch (System.Xml.XmlException) { return new CloudSaveRules(Array.Empty<Rule>()); }
    }

    public bool Covers(string cloudPath)
    {
        var path = Normalize(cloudPath);
        foreach (var rule in Rules)
            if (HasRoot(rule.Pattern) && Matches(rule.Pattern, path)) return rule.Include;
        return false;
    }

    public IReadOnlyList<string> SearchFolders()
    {
        var folders = new List<string>();
        foreach (var rule in Rules.Where(r => r.Include && HasRoot(r.Pattern)))
        {
            var segments = rule.Pattern.TrimEnd('/').Split('/');
            var fixedCount = rule.Pattern.EndsWith('/') ? segments.Length : segments.Length - 1;
            var wild = Array.FindIndex(segments, s => s.Contains('*') || s.Contains('?'));
            if (wild >= 0) fixedCount = Math.Min(fixedCount, wild);
            var folder = string.Join('/', segments.Take(fixedCount));
            if (folder.Length > 0 && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
        }
        return folders.Where(f => !folders.Any(o => o.Length < f.Length && f.StartsWith(o + "/", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    internal static bool Matches(string pattern, string path)
    {
        if (pattern.EndsWith('/')) return path.StartsWith(pattern, StringComparison.OrdinalIgnoreCase);
        var regex = "^" + Regex.Escape(pattern).Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(path, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    private static bool HasRoot(string pattern) => pattern.StartsWith('%') && pattern.IndexOf('%', 1) > 1;

    private static string Normalize(string path) => path.Trim().Replace('\\', '/');
}

public sealed record CloudSaveFile(string Href, long Size, string Md5, string Path, DateTimeOffset? Created, DateTimeOffset? LastModified);

public static class CloudSaveManifest
{
    public static readonly XNamespace Ns = "http://origin.com/cloudsaves/manifest";

    public static List<CloudSaveFile> Parse(string? xml)
    {
        var files = new List<CloudSaveFile>();
        if (string.IsNullOrWhiteSpace(xml)) return files;
        try
        {
            foreach (var f in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "file"))
            {
                var local = f.Elements().FirstOrDefault(e => e.Name.LocalName == "localName");
                if (local is null || (string?)f.Attribute("href") is not { Length: > 0 } href || (string?)f.Attribute("md5") is not { Length: > 0 } md5) continue;
                files.Add(new CloudSaveFile(href, long.TryParse((string?)f.Attribute("size"), out var size) ? size : -1, md5,
                    local.Value.Trim().Replace('\\', '/'), Date(local.Attribute("created")), Date(local.Attribute("lastModified"))));
            }
        }
        catch (System.Xml.XmlException) { }
        return files;
    }

    public static string Write(IEnumerable<CloudSaveFile> files)
    {
        var root = new XElement(Ns + "manifest",
            files.Select(f => new XElement(Ns + "file",
                new XAttribute("href", f.Href), new XAttribute("size", f.Size), new XAttribute("md5", f.Md5),
                new XElement(Ns + "localName",
                    f.Created is { } c ? new XAttribute("created", Stamp(c)) : null,
                    f.LastModified is { } m ? new XAttribute("lastModified", Stamp(m)) : null,
                    f.Path))));
        return new XDeclaration("1.0", "UTF-8", null) + root.ToString(SaveOptions.DisableFormatting);
    }

    public static string ContentHref(long size, byte[] md5) => $"content/{size}-{Convert.ToHexStringLower(md5)}";

    private static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset? Date(XAttribute? a) =>
        DateTimeOffset.TryParse((string?)a, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
}

public enum SaveSide { Same, Cloud, Local, Choose }

public static class CloudSaveSync
{
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

    public static (SaveSide Winner, bool Conflict) Decide(string? local, DateTimeOffset? localTime, string? cloud, DateTimeOffset? cloudTime, string? synced)
    {
        if (local is null && cloud is null) return (SaveSide.Same, false);
        if (local is null) return (SaveSide.Cloud, false);
        if (cloud is null) return (SaveSide.Local, false);
        if (local == cloud) return (SaveSide.Same, false);
        if (synced == local) return (SaveSide.Cloud, false);
        if (synced == cloud) return (SaveSide.Local, false);
        if (synced is null) return (SaveSide.Choose, true);
        var localNewer = localTime is { } l && cloudTime is { } c && l > c + Slack;
        return (localNewer ? SaveSide.Local : SaveSide.Cloud, true);
    }
}
