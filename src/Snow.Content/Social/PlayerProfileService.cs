using System.Text.Json;
using Snow.Content.Library;

namespace Snow.Content.Social;

public enum OwnedKind { Game, Addon, Extra }

public sealed record PlayerOwnedItem(string OfferId, string Name, string? Slug, OwnedKind Kind, int MasterTitleId)
{
    public bool BaseGameElsewhere { get; init; }
}

public sealed record PlayerProfile(
    EaPlayer Player,
    int FriendsTotal,
    IReadOnlyList<EaPlayer> Friends,
    int MutualFriends,
    IReadOnlyList<PlayerOwnedItem> Owned)
{
    public IEnumerable<PlayerOwnedItem> Games => Owned.Where(o => o.Kind == OwnedKind.Game)
        .OrderBy(o => o.Slug is null)
        .DistinctBy(o => o.Slug ?? o.OfferId, StringComparer.OrdinalIgnoreCase)
        .DistinctBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
        .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase);
    public IEnumerable<PlayerOwnedItem> Addons => Owned.Where(o => o.Kind == OwnedKind.Addon);
    public IEnumerable<PlayerOwnedItem> Extras => Owned.Where(o => o.Kind == OwnedKind.Extra);
}

public sealed record OwnedEntry(string OfferId, string? ProductName, string? Slug);

public sealed record CatalogInfo(string OfferId, string? Name, string? DisplayType, int MasterTitleId);

public sealed class PlayerProfileService(SalGraphQlClient sal)
{
    private const int PageSize = 100;

    private const string PlayerFields =
        "pd psd displayName uniqueName nickname relationship avatar { large { path } medium { path } small { path } }";

    public async Task<PlayerProfile?> GetAsync(string pd, CancellationToken cancellationToken)
    {
        var head = await sal.RawQueryAsync(
            $"query($pd: ID!) {{ playerByPd(pd: $pd) {{ {PlayerFields} mutualFriends {{ totalCount }} }} }}",
            new { pd }, cancellationToken).ConfigureAwait(false);
        if (!head.TryGetProperty("playerByPd", out var p) || p.ValueKind != JsonValueKind.Object) return null;
        if (PlayerOf(p) is not { } player) return null;
        var mutual = p.TryGetProperty("mutualFriends", out var m) ? Count(m) : 0;

        var friendsTask = FriendsAsync(pd, cancellationToken);
        var ownedTask = OwnedAsync(pd, cancellationToken);
        var (friendsTotal, friends) = await friendsTask.ConfigureAwait(false);
        var entries = await ownedTask.ConfigureAwait(false);
        var catalog = await CatalogAsync(entries.Select(e => e.OfferId).ToList(), cancellationToken).ConfigureAwait(false);
        var owned = Classify(entries, catalog);
        return new PlayerProfile(player, friendsTotal, friends, mutual, await WithGameSlugsAsync(owned, cancellationToken).ConfigureAwait(false));
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string?> SlugByTitle = new();

    private async Task<IReadOnlyList<PlayerOwnedItem>> WithGameSlugsAsync(IReadOnlyList<PlayerOwnedItem> items, CancellationToken cancellationToken)
    {
        foreach (var title in items.Where(i => i.Kind == OwnedKind.Game && i.Slug is null && i.MasterTitleId > 0).Select(i => i.MasterTitleId).Distinct())
        {
            if (SlugByTitle.ContainsKey(title)) continue;
            try
            {
                var data = await sal.RawQueryAsync("query($id: String!) { game(masterTitleId: $id, locale: \"en-us\") { slug } }",
                    new { id = title.ToString(System.Globalization.CultureInfo.InvariantCulture) }, cancellationToken).ConfigureAwait(false);
                SlugByTitle[title] = data.TryGetProperty("game", out var game) ? Str(game, "slug") : null;
            }
            catch (SalGraphQlException) { }
        }
        return items.Select(i => i.Kind == OwnedKind.Game && i.Slug is null && SlugByTitle.TryGetValue(i.MasterTitleId, out var slug) && slug is not null
            ? i with { Slug = slug } : i).ToList();
    }

    private async Task<(int Total, List<EaPlayer> Friends)> FriendsAsync(string pd, CancellationToken cancellationToken)
    {
        var friends = new List<EaPlayer>();
        var total = 0;
        for (var offset = 0; offset < 2000; offset += PageSize)
        {
            var data = await sal.RawQueryAsync(
                $"query($pd: ID!, $offset: Int!, $limit: Int!) {{ playerByPd(pd: $pd) {{ friends(paging: {{offset: $offset, limit: $limit}}) {{ totalCount hasNextPage items {{ player {{ {PlayerFields} }} }} }} }} }}",
                new { pd, offset, limit = PageSize }, cancellationToken).ConfigureAwait(false);
            if (!data.TryGetProperty("playerByPd", out var p) || !p.TryGetProperty("friends", out var page) || page.ValueKind != JsonValueKind.Object) break;
            total = Count(page);
            foreach (var item in Items(page))
                if (item.TryGetProperty("player", out var f) && PlayerOf(f) is { } friend) friends.Add(friend);
            if (!(page.TryGetProperty("hasNextPage", out var next) && next.ValueKind == JsonValueKind.True)) break;
        }
        await new FriendsService(sal).FillNamesAsync(friends, cancellationToken).ConfigureAwait(false);
        return (Math.Max(total, friends.Count), friends);
    }

    private static EaPlayer? PlayerOf(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || Str(element, "pd") is not { } pd) return null;
        string? avatar = null;
        if (element.TryGetProperty("avatar", out var a) && a.ValueKind == JsonValueKind.Object)
            foreach (var size in new[] { "large", "medium", "small" })
                if (a.TryGetProperty(size, out var img) && Str(img, "path") is { Length: > 0 } path) { avatar = path; break; }
        var nickname = Str(element, "nickname");
        return new EaPlayer(pd, Str(element, "psd"), FriendsService.BestName(Str(element, "displayName"), nickname, pd),
            Str(element, "uniqueName"), nickname, Str(element, "relationship"), avatar);
    }

    private async Task<List<OwnedEntry>> OwnedAsync(string pd, CancellationToken cancellationToken)
    {
        var entries = new List<OwnedEntry>();
        string? next = null;
        for (var page = 0; page < 50; page++)
        {
            var data = await sal.RawQueryAsync(
                "query($pd: ID!, $limit: Int, $next: String) { playerByPd(pd: $pd) { ownedGameProducts(paging: {limit: $limit, next: $next}) { next items { originOfferId product { name gameSlug } } } } }",
                new { pd, limit = PageSize, next }, cancellationToken).ConfigureAwait(false);
            if (!data.TryGetProperty("playerByPd", out var p) || !p.TryGetProperty("ownedGameProducts", out var owned) || owned.ValueKind != JsonValueKind.Object) break;
            foreach (var item in Items(owned))
            {
                if (Str(item, "originOfferId") is not { Length: > 0 } offer) continue;
                var product = item.TryGetProperty("product", out var pr) && pr.ValueKind == JsonValueKind.Object ? pr : default;
                entries.Add(new OwnedEntry(offer, product.ValueKind == JsonValueKind.Object ? Str(product, "name") : null,
                    product.ValueKind == JsonValueKind.Object ? Str(product, "gameSlug") : null));
            }
            next = Str(owned, "next");
            if (string.IsNullOrEmpty(next)) break;
        }
        return entries;
    }

    private async Task<List<CatalogInfo>> CatalogAsync(IReadOnlyList<string> offerIds, CancellationToken cancellationToken)
    {
        var all = new List<CatalogInfo>();
        var content = new ContentService(sal);
        foreach (var chunk in offerIds.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(50))
        {
            JsonElement arr;
            try { arr = await content.GetLegacyCatalogRawAsync(chunk, null, cancellationToken).ConfigureAwait(false); }
            catch (SalGraphQlException) { continue; }
            if (arr.ValueKind != JsonValueKind.Array) continue;
            foreach (var o in arr.EnumerateArray())
                if (Str(o, "offerId") is { } id)
                    all.Add(new CatalogInfo(id, Str(o, "displayName"), Str(o, "displayType"),
                        int.TryParse(Str(o, "primaryMasterTitleId"), out var title) ? title : 0));
        }
        return all;
    }

    public static IReadOnlyList<PlayerOwnedItem> Classify(IEnumerable<OwnedEntry> entries, IEnumerable<CatalogInfo> catalog)
    {
        var info = catalog.GroupBy(c => c.OfferId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var items = new List<PlayerOwnedItem>();
        foreach (var e in entries.DistinctBy(e => e.OfferId, StringComparer.OrdinalIgnoreCase))
        {
            info.TryGetValue(e.OfferId, out var c);
            var name = Clean(e.ProductName is { Length: > 0 } pn ? pn : c?.Name);
            if (name.Length == 0) continue;
            var kind = c?.DisplayType switch
            {
                "FullGame" when !IsBeta(name) => OwnedKind.Game,
                "Addon" or "Expansion" => OwnedKind.Addon,
                null when e.Slug is not null && !IsBeta(name) => OwnedKind.Game,
                _ => OwnedKind.Extra,
            };
            items.Add(new PlayerOwnedItem(e.OfferId, name, e.Slug, kind, c?.MasterTitleId ?? 0));
        }

        var slugs = items.Where(i => i.Slug is not null && i.MasterTitleId > 0).GroupBy(i => i.MasterTitleId).ToDictionary(g => g.Key, g => g.First().Slug);
        items = items.Select(i => i.Kind == OwnedKind.Game && i.Slug is null && i.MasterTitleId > 0 && slugs.TryGetValue(i.MasterTitleId, out var slug) ? i with { Slug = slug } : i).ToList();

        var gameTitles = items.Where(i => i.Kind == OwnedKind.Game && i.MasterTitleId > 0).Select(i => i.MasterTitleId).ToHashSet();
        items = items.Select(i => i.Kind == OwnedKind.Addon && i.MasterTitleId > 0 && !gameTitles.Contains(i.MasterTitleId)
            ? i with { BaseGameElsewhere = true } : i).ToList();

        return items.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsBeta(string name) =>
        name.Contains("Beta", StringComparison.OrdinalIgnoreCase) || name.Contains("Trial", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Alpha", StringComparison.OrdinalIgnoreCase) || name.Contains("Playtest", StringComparison.OrdinalIgnoreCase);

    private static string Clean(string? name) => (name ?? "").Replace("™", "").Replace("®", "").Trim();

    private static int Count(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("totalCount", out var t) && t.TryGetInt32(out var n) ? n : 0;

    private static IEnumerable<JsonElement> Items(JsonElement parent) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
