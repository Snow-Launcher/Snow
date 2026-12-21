namespace Snow.Core.Game;

public sealed record KnownGame(string Alias, string Slug, string? EntitlementGroup = null);

public static class KnownGames
{
    public static readonly KnownGame Bf3 = new("bf3", "battlefield-3");
    public static readonly KnownGame Bfh = new("bfh", "battlefield-hardline");
    public static readonly KnownGame Bf4 = new("bf4", "battlefield-4");
    public static readonly KnownGame Bf1 = new("bf1", "battlefield-1");
    public static readonly KnownGame Bfv = new("bfv", "battlefield-5", "BF19PC");
    public static readonly KnownGame Bf2042 = new("bf2042", "battlefield-2042");
    public static readonly KnownGame Sims4 = new("sims4", "the-sims-4", "THESIMS4PC");

    public static readonly KnownGame NfsMw = new("nfsmw", "need-for-speed-most-wanted");
    public static readonly KnownGame NfsRivals = new("nfsrivals", "need-for-speed-rivals");
    public static readonly KnownGame MohPa = new("mohpa", "medal-of-honor-pacific-assault");
    public static readonly KnownGame Bf1942 = new("bf1942", "battlefield-1942");
    public static readonly KnownGame Pvz = new("pvz", "plants-vs-zombies");

    public static readonly IReadOnlyList<KnownGame> All =
        new[] { Bf3, Bfh, Bf4, Bf1, Bfv, Bf2042, Sims4, NfsMw, NfsRivals, MohPa, Bf1942, Pvz };

    public static KnownGame? ByAlias(string alias) =>
        All.FirstOrDefault(g => g.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase));

    public static KnownGame? BySlug(string? slug) =>
        string.IsNullOrEmpty(slug) ? null : All.FirstOrDefault(g => g.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));
}
