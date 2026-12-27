using System.Text.Json;
using System.Text.Json.Serialization;
using static Snow.Content.JsonFields;

namespace Snow.Content.Library;

public enum EaPlayTier
{
    Standard,
    Pro,
}

public sealed record VaultGame(string Name, string OfferId, string Slug, string? PackArt, string? KeyArt, bool InLibrary = false,
    [property: JsonRequired] string? PackageOf = null)
{
    public bool IsPackageOf(IEnumerable<string> gameNames) =>
        PackageOf is not null && OtherStoreGames.Slugify(PackageOf) is { Length: > 0 } game && gameNames.Any(n => OtherStoreGames.Slugify(n) == game);

    public bool Matches(string query) =>
        string.Equals(OfferId, query, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Slug, query, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(OtherStoreGames.Slugify(Name), OtherStoreGames.Slugify(query), StringComparison.OrdinalIgnoreCase);
}

public sealed record VaultGrant(bool Success, IReadOnlyList<string> OfferIds, string? EntitlementType, IReadOnlyList<string> Errors);

public sealed class EaPlayCatalog(SalGraphQlClient sal)
{
    private const int BatchSize = 50;

    private static readonly string[] NoAnswer = ["EA sent no answer"];

    private const string SearchQuery = """
        query($tiers: [String!]) {
          gameSearch(filter: {gameTypes: [BASE_GAME, COLLECTION], subscriptionAvailabilitiesWithFreeToPlay: $tiers}, paging: {limit: 1000}) {
            items { slug }
          }
        }
        """;

    private const string GamesQuery = """
        query($slugs: [String!]!) {
          games(slugs: $slugs, locale: "DEFAULT") {
            items {
              slug
              title
              packArt { aspect9x16Image { path } }
              keyArt { aspect16x9Image { path } }
              products { items { name originOfferId availableInSubscription { slug } trialDetails { trialType } } }
            }
          }
        }
        """;

    private const string GrantMutation = """
        mutation grantEntitlement($input: GrantEntitlementInput!) {
          grantEntitlement(input: $input) {
            success
            entitledOfferIds
            entitlementType
            errors { __typename }
          }
        }
        """;

    public static string TierSlug(EaPlayTier tier) => tier == EaPlayTier.Pro ? "origin-access-premier" : "origin-access-basic";

    public async Task<IReadOnlyList<VaultGame>> GetAsync(EaPlayTier tier, CancellationToken cancellationToken)
    {
        var tierSlug = TierSlug(tier);
        var search = await sal.RawQueryAsync(SearchQuery, new { tiers = new[] { tierSlug } }, cancellationToken).ConfigureAwait(false);
        var games = new List<VaultGame>();
        foreach (var batch in ReadSlugs(search).Chunk(BatchSize))
        {
            var data = await sal.RawQueryAsync(GamesQuery, new { slugs = batch }, cancellationToken).ConfigureAwait(false);
            games.AddRange(ReadGames(data, tierSlug));
        }
        var distinct = games.DistinctBy(g => g.OfferId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return MarkPackages(distinct, await PackagesAsync(distinct, cancellationToken).ConfigureAwait(false));
    }

    private async Task<Dictionary<string, string>> PackagesAsync(IReadOnlyList<VaultGame> games, CancellationToken cancellationToken)
    {
        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var content = new ContentService(sal);
        try
        {
            foreach (var batch in games.Select(g => g.OfferId).Chunk(BatchSize))
            {
                var offers = await content.GetLegacyCatalogRawAsync(batch, null, cancellationToken).ConfigureAwait(false);
                foreach (var (offerId, name) in ReadPackages(offers)) packages[offerId] = name;
            }
        }
        catch (SalGraphQlException) { }
        return packages;
    }

    public static IReadOnlyList<VaultGame> MarkPackages(IEnumerable<VaultGame> games, IReadOnlyDictionary<string, string> packages) =>
        games.Select(g => packages.TryGetValue(g.OfferId, out var name) ? g with { PackageOf = name } : g).ToList();

    public static IReadOnlyDictionary<string, string> ReadPackages(JsonElement legacyOffers)
    {
        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (legacyOffers.ValueKind != JsonValueKind.Array) return packages;
        foreach (var offer in legacyOffers.EnumerateArray())
        {
            if (offer.ValueKind != JsonValueKind.Object || !string.IsNullOrEmpty(Str(offer, "contentId"))) continue;
            if (Str(offer, "offerId") is { Length: > 0 } offerId && Str(offer, "displayName")?.Trim() is { Length: > 0 } name) packages[offerId] = name;
        }
        return packages;
    }

    public async Task<VaultGrant> GrantAsync(string offerId, CancellationToken cancellationToken)
    {
        var data = await sal.RawQueryAsync(GrantMutation, new { input = new { offerId } }, cancellationToken).ConfigureAwait(false);
        return ReadGrant(data);
    }

    public static IReadOnlyList<string> ReadSlugs(JsonElement data)
    {
        if (!data.TryGetProperty("gameSearch", out var search) || !search.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        return items.EnumerateArray().Select(i => Str(i, "slug")).OfType<string>().Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<VaultGame> ReadGames(JsonElement data, string tierSlug)
    {
        var games = new List<VaultGame>();
        if (!data.TryGetProperty("games", out var root) || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return games;
        foreach (var game in items.EnumerateArray())
        {
            if (Str(game, "slug") is not { Length: > 0 } slug) continue;
            var title = Str(game, "title")?.Trim();
            var packArt = ImagePath(game, "packArt", "aspect9x16Image");
            var keyArt = ImagePath(game, "keyArt", "aspect16x9Image");
            if (!game.TryGetProperty("products", out var products) || !products.TryGetProperty("items", out var list) || list.ValueKind != JsonValueKind.Array) continue;
            foreach (var product in list.EnumerateArray())
            {
                if (Str(product, "originOfferId") is not { Length: > 0 } offerId || IsTrial(product) || !InTier(product, tierSlug)) continue;
                var name = Str(product, "name")?.Trim();
                games.Add(new VaultGame(string.IsNullOrEmpty(name) ? title ?? slug : name, offerId, slug, packArt, keyArt));
            }
        }
        return games;
    }

    public static IReadOnlyList<VaultGame> MarkOwned(IEnumerable<VaultGame> games, IEnumerable<OwnedGame> owned)
    {
        var ownedList = owned.ToList();
        var offers = ownedList.Select(g => g.OfferId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slugs = ownedList.Select(g => g.GameSlug).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Select(g => g with
        {
            InLibrary = offers.Contains(g.OfferId) || slugs.Contains(g.Slug) || g.IsPackageOf(ownedList.Select(o => o.Name)),
        }).ToList();
    }

    public static VaultGrant ReadGrant(JsonElement data)
    {
        if (!data.TryGetProperty("grantEntitlement", out var grant) || grant.ValueKind != JsonValueKind.Object)
            return new VaultGrant(false, Array.Empty<string>(), null, NoAnswer);
        var success = grant.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
        var offers = grant.TryGetProperty("entitledOfferIds", out var o) && o.ValueKind == JsonValueKind.Array
            ? o.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList()
            : new List<string>();
        var errors = grant.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => Str(x, "__typename")).OfType<string>().ToList()
            : new List<string>();
        return new VaultGrant(success, offers, Str(grant, "entitlementType"), errors);
    }

    private static bool IsTrial(JsonElement product) =>
        product.TryGetProperty("trialDetails", out var t) && t.ValueKind == JsonValueKind.Object;

    private static bool InTier(JsonElement product, string tierSlug) =>
        product.TryGetProperty("availableInSubscription", out var subs) && subs.ValueKind == JsonValueKind.Array &&
        subs.EnumerateArray().Any(s => string.Equals(Str(s, "slug"), tierSlug, StringComparison.OrdinalIgnoreCase));

    private static string? ImagePath(JsonElement o, string outer, string inner) =>
        o.TryGetProperty(outer, out var a) && a.ValueKind == JsonValueKind.Object &&
        a.TryGetProperty(inner, out var b) && b.ValueKind == JsonValueKind.Object ? Str(b, "path") : null;
}
