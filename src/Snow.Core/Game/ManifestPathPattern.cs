using System.Text.RegularExpressions;

namespace Snow.Core.Game;

public static class ManifestPathPattern
{
    public static Regex ToRegex(string pattern)
    {
        var path = pattern.Trim().Replace('\\', '/').TrimStart('/');
        var wholeFolder = path.EndsWith('/');
        var body = Regex.Escape(path).Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal);
        return new Regex("^" + body + (wholeFolder ? ".*" : "") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
}
