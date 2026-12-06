using System.Text.RegularExpressions;

namespace Snow.App;

public static partial class GameNames
{
    public static string Clean(string name)
    {
        var clean = name;
        foreach (var mark in new[] { "™", "®", "(TM)", "(R)" }) clean = clean.Replace(mark, "", StringComparison.OrdinalIgnoreCase);
        clean = clean.Trim();
        return EditionSuffix().Replace(clean, "").Trim();
    }

    [GeneratedRegex(@"\s+(Digital Deluxe|Game of the Year|EA Play|Year \d+|[A-Za-z]+)\s+Edition$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionSuffix();
}
