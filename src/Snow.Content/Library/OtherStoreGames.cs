using System.Text.Json;

namespace Snow.Content.Library;

public sealed record OtherStoreGame(string OfferId, string Name, string GroupName, int MasterTitleId, string? StoreSlug = null)
{
    public string Slug => StoreSlug ?? OtherStoreGames.Slugify(Name);

    public bool SlugGuessed => StoreSlug is null;

    public bool Matches(string query) =>
        string.Equals(Slug, query, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(OtherStoreGames.Slugify(Name), OtherStoreGames.Slugify(query), StringComparison.OrdinalIgnoreCase);
}

public static class OtherStoreGames
{
    public static async Task<IReadOnlyList<OtherStoreGame>> FindAsync(
        SalGraphQlClient sal, IReadOnlyCollection<OwnedGame> owned, CancellationToken cancellationToken)
    {
        var entitlements = await new SdkEntitlementsService(sal).GetAsync(null, cancellationToken).ConfigureAwait(false);
        var ownedOffers = owned.Select(g => g.OfferId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var byOffer = entitlements.Where(e => !string.IsNullOrEmpty(e.ItemId)).GroupBy(e => e.ItemId!, StringComparer.OrdinalIgnoreCase);
        var candidates = byOffer
            .Where(g => !ownedOffers.Contains(g.Key))
            .Where(g => !g.Any(e => Has(e.EntitlementTag, "TRIAL") || Has(e.EntitlementTag, "BETA")))
            .ToDictionary(g => g.Key, g => g.Select(e => e.GroupName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "",
                StringComparer.OrdinalIgnoreCase);
        if (candidates.Count == 0) return Array.Empty<OtherStoreGame>();

        var content = new ContentService(sal);
        var ownedTitles = new HashSet<int>();
        var boughtOffers = owned.Where(g => !g.IsVault).Select(g => g.OfferId).ToList();
        foreach (var o in await CatalogAsync(content, boughtOffers, null, cancellationToken).ConfigureAwait(false))
            if (MasterTitle(o) is > 0 and var id) ownedTitles.Add(id);

        var games = new List<OtherStoreGame>();
        foreach (var o in await CatalogAsync(content, candidates.Keys.ToList(), null, cancellationToken).ConfigureAwait(false))
        {
            if (Str(o, "displayType") != "FullGame") continue;
            var offerId = Str(o, "offerId");
            var name = Str(o, "displayName");
            var title = MasterTitle(o);
            if (offerId is null || ownedTitles.Contains(title) || Has(name, "Beta")) continue;
            if (string.IsNullOrEmpty(name))
            {
                try
                {
                    var named = await CatalogAsync(content, new[] { offerId }, "en", cancellationToken).ConfigureAwait(false);
                    name = named.Select(n => Str(n, "displayName")).FirstOrDefault(n => !string.IsNullOrEmpty(n));
                }
                catch (SalGraphQlException) { }
            }
            candidates.TryGetValue(offerId, out var group);
            games.Add(new OtherStoreGame(offerId, string.IsNullOrEmpty(name) ? offerId : name, group ?? "", title));
        }
        if (games.Count == 0) return games;
        var slugs = await StoreSlugsAsync(sal, games.Select(g => g.OfferId).ToList(), cancellationToken).ConfigureAwait(false);
        return games.Select(g => g with { StoreSlug = slugs.GetValueOrDefault(g.OfferId) }).ToList();
    }

    public static async Task<IReadOnlyList<OwnedGame>> FindExpansionsAsync(SalGraphQlClient sal, string entitlementGroup, int masterTitleId,
        IReadOnlyCollection<string> known, CancellationToken cancellationToken)
    {
        var entitlements = await new SdkEntitlementsService(sal).GetAsync(entitlementGroup, cancellationToken).ConfigureAwait(false);
        var offers = entitlements
            .Where(e => !string.IsNullOrEmpty(e.ItemId) && !Has(e.EntitlementTag, "TRIAL") && !Has(e.EntitlementTag, "BETA"))
            .Select(e => e.ItemId!).Where(o => !known.Contains(o, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (offers.Count == 0) return [];
        var content = new ContentService(sal);
        var found = Expansions(await CatalogAsync(content, offers, null, cancellationToken).ConfigureAwait(false), masterTitleId);
        var unnamed = found.Where(g => g.Name == g.OfferId).Select(g => g.OfferId).ToList();
        if (unnamed.Count == 0) return found;
        try
        {
            var names = (await CatalogAsync(content, unnamed, "en", cancellationToken).ConfigureAwait(false))
                .Where(o => Str(o, "offerId") is { Length: > 0 } && Str(o, "displayName") is { Length: > 0 })
                .ToDictionary(o => Str(o, "offerId")!, o => Str(o, "displayName")!, StringComparer.OrdinalIgnoreCase);
            return found.Select(g => names.TryGetValue(g.OfferId, out var name) ? g with { Name = name } : g).ToList();
        }
        catch (SalGraphQlException)
        {
            return found;
        }
    }

    internal static IReadOnlyList<OwnedGame> Expansions(IEnumerable<JsonElement> catalog, int masterTitleId) =>
        catalog.Where(o => Str(o, "displayType") is "Expansion" or "Addon" && MasterTitle(o) == masterTitleId && Str(o, "offerId") is { Length: > 0 }
                    && o.TryGetProperty("isDownloadable", out var downloadable) && downloadable.ValueKind == JsonValueKind.True)
            .Select(o => new OwnedGame(Str(o, "offerId")!, Str(o, "displayName") is { Length: > 0 } name ? name : Str(o, "offerId")!,
                Downloadable: true, "DIGITAL_EXTRA_CONTENT", null, null, "ACTIVE", ["PURCHASE"]))
            .DistinctBy(g => g.OfferId, StringComparer.OrdinalIgnoreCase).ToList();

    private const string StoreSlugQuery = "query($ids: [String!]!) { gameProducts(offerIds: $ids) { items { originOfferId gameSlug } } }";

    public static async Task<Dictionary<string, string>> StoreSlugsAsync(SalGraphQlClient sal, IReadOnlyList<string> offerIds, CancellationToken cancellationToken)
    {
        var slugs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in offerIds.Chunk(50))
            foreach (var (offer, slug) in ReadStoreSlugs(await sal.RawQueryAsync(StoreSlugQuery, new { ids = chunk }, cancellationToken).ConfigureAwait(false)))
                slugs.TryAdd(offer, slug);
        return slugs;
    }

    internal static IEnumerable<(string Offer, string Slug)> ReadStoreSlugs(JsonElement data)
    {
        if (!data.TryGetProperty("gameProducts", out var products) || !products.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var item in items.EnumerateArray())
            if (Str(item, "originOfferId") is { Length: > 0 } offer && Str(item, "gameSlug") is { Length: > 0 } slug)
                yield return (offer, slug);
    }

    private static async Task<List<JsonElement>> CatalogAsync(
        ContentService content, IReadOnlyList<string> offerIds, string? locale, CancellationToken cancellationToken)
    {
        var all = new List<JsonElement>();
        foreach (var chunk in offerIds.Chunk(50))
        {
            var arr = await content.GetLegacyCatalogRawAsync(chunk, locale, cancellationToken).ConfigureAwait(false);
            if (arr.ValueKind == JsonValueKind.Array) all.AddRange(arr.EnumerateArray());
        }
        return all;
    }

    private static readonly string[] Editions =
        { "definitive", "deluxe", "ultimate", "premium", "gold", "standard", "limited", "elite", "complete", "game of the year" };

    public static string Slugify(string name)
    {
        var s = name.ToLowerInvariant().Replace("™", "").Replace("®", "").Replace("©", "");
        foreach (var edition in Editions)
            if (s.EndsWith(" " + edition + " edition", StringComparison.Ordinal)) { s = s[..^(edition.Length + 9)]; break; }
        var chars = s.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }

    private static int MasterTitle(JsonElement o) => int.TryParse(Str(o, "primaryMasterTitleId"), out var id) ? id : 0;

    private static bool Has(string? s, string part) => s?.Contains(part, StringComparison.OrdinalIgnoreCase) ?? false;

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
