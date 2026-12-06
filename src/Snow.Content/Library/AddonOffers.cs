using System.Collections.Concurrent;
using System.Text.Json;

namespace Snow.Content.Library;

public sealed record AddonOffer(
    string OfferId, string Name, string? Type, string? Description, bool Owned, bool CanPurchase, bool Published,
    string? PublishedDate, string Price, string ListPrice, string? DisplayPrice, string? DisplayListPrice, string? Currency,
    bool Discounted);

public sealed class AddonOffers
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);

    private readonly Func<CancellationToken, Task<SalGraphQlClient?>> _sal;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, Task<IReadOnlyList<AddonOffer>> Offers)> _cache = new();

    public AddonOffers(Func<CancellationToken, Task<SalGraphQlClient?>> sal) => _sal = sal;

    public async Task<IReadOnlyList<AddonOffer>> GetAsync(string masterTitleId, IReadOnlyCollection<string> offerIds, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.Now;
        var entry = _cache.AddOrUpdate(masterTitleId,
            _ => (now, FetchAsync(masterTitleId, cancellationToken)),
            (_, old) => now - old.At < Keep && !old.Offers.IsFaulted ? old : (now, FetchAsync(masterTitleId, cancellationToken)));
        var all = await entry.Offers.ConfigureAwait(false);
        if (offerIds.Count == 0) return all;
        var wanted = offerIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(o => wanted.Contains(o.OfferId)).ToList();
    }

    private async Task<IReadOnlyList<AddonOffer>> FetchAsync(string masterTitleId, CancellationToken cancellationToken)
    {
        var sal = await _sal(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("Not signed in.");
        var data = await sal.RawQueryAsync("""
            query($masterTitleId: String!) { me { addonSearch(input: { masterTitleId: $masterTitleId, categoryId: "", offerIds: [], platform: "" }) {
              addonOffers { offerId displayName originDisplayType longDescription isOwned userCanPurchase isPublished publishedDate
                            price listPrice displayPrice displayListPrice currency isDiscount } } } }
            """, new { masterTitleId }, cancellationToken).ConfigureAwait(false);
        return Parse(data);
    }

    internal static IReadOnlyList<AddonOffer> Parse(JsonElement data)
    {
        var list = new List<AddonOffer>();
        if (!data.TryGetProperty("me", out var me) || !me.TryGetProperty("addonSearch", out var search) || search.ValueKind != JsonValueKind.Object ||
            !search.TryGetProperty("addonOffers", out var offers) || offers.ValueKind != JsonValueKind.Array) return list;
        foreach (var o in offers.EnumerateArray())
        {
            if (Str(o, "offerId") is not { Length: > 0 } id) continue;
            list.Add(new AddonOffer(id, Str(o, "displayName") ?? id, Str(o, "originDisplayType"), Str(o, "longDescription"),
                Bool(o, "isOwned"), Bool(o, "userCanPurchase"), Bool(o, "isPublished"), Str(o, "publishedDate"),
                Str(o, "price") ?? "0", Str(o, "listPrice") ?? Str(o, "price") ?? "0", Str(o, "displayPrice"), Str(o, "displayListPrice"),
                Str(o, "currency"), Bool(o, "isDiscount")));
        }
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
