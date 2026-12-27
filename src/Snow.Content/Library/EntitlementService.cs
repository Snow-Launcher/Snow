using System.Text.Json;
using static Snow.Content.JsonFields;

namespace Snow.Content.Library;

public sealed class EntitlementService
{
    private readonly SalGraphQlClient _sal;

    public EntitlementService(SalGraphQlClient sal) => _sal = sal;

    public async Task<IReadOnlyList<OwnedGame>> GetOwnedGamesAsync(CancellationToken cancellationToken)
    {
        var games = await GetOwnedAsync("DIGITAL_FULL_GAME", cancellationToken).ConfigureAwait(false);
        if (!SharedBattlefield.IsIn(games)) return games;
        try { return SharedBattlefield.Split(games, await GetOwnedExtraContentAsync(cancellationToken).ConfigureAwait(false)); }
        catch (SalGraphQlException) { return games; }
    }

    public Task<IReadOnlyList<OwnedGame>> GetOwnedExtraContentAsync(CancellationToken cancellationToken) =>
        GetOwnedAsync("DIGITAL_EXTRA_CONTENT", cancellationToken);

    internal const int PageSize = 200;
    private static readonly string[] PcPlatform = ["PC"];
    private const int MaxPages = 100;

    private async Task<IReadOnlyList<OwnedGame>> GetOwnedAsync(string productType, CancellationToken cancellationToken)
    {
        var games = new List<OwnedGame>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? next = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var data = await _sal.QueryAsync(
                PersistedQueries.GetPreloadedOwnedGames,
                PersistedQueries.Load(PersistedQueries.GetPreloadedOwnedGames),
                new { limit = PageSize, next, isMac = false, type = new[] { productType }, platforms = PcPlatform },
                cancellationToken).ConfigureAwait(false);
            var (items, following) = ReadPage(data);
            games.AddRange(items);
            if (following is null) return games;
            if (!seen.Add(following)) throw new SalGraphQlException($"EA's owned-games list repeated its page \"{following}\".");
            next = following;
        }
        throw new SalGraphQlException($"EA's owned-games list didn't end after {MaxPages} pages.");
    }

    internal static (List<OwnedGame> Items, string? Next) ReadPage(JsonElement data)
    {
        var games = new List<OwnedGame>();
        if (!data.TryGetProperty("me", out var me) || !me.TryGetProperty("ownedGameProducts", out var owned)) return (games, null);
        if (owned.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (ParseOwnedGame(item) is { } g) games.Add(g);
            }
        }
        var next = owned.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } text ? text : null;
        return (games, next);
    }

    public async Task<OwnedGame?> FindBattlefield3Async(CancellationToken cancellationToken)
    {
        var games = await GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);
        return games.FirstOrDefault(g =>
            (g.Name?.Contains("Battlefield 3", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (g.BaseTitle?.Contains("Battlefield 3", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (g.GameSlug?.Equals("battlefield-3", StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private static OwnedGame? ParseOwnedGame(JsonElement item)
    {
        var offerId = Str(item, "originOfferId") ?? Str(item, "id");
        if (offerId is null) return null;

        var status = Str(item, "status");
        string name = offerId, gameType = "", baseTitle = "", slug = "";
        bool downloadable = false;
        string? trial = null;
        var ownership = new List<string>();

        if (item.TryGetProperty("product", out var product) && product.ValueKind == JsonValueKind.Object)
        {
            name = Str(product, "name") ?? offerId;
            slug = Str(product, "gameSlug") ?? "";
            downloadable = product.TryGetProperty("downloadable", out var d) && d.ValueKind == JsonValueKind.True;
            if (product.TryGetProperty("trialDetails", out var details) && details.ValueKind == JsonValueKind.Object) trial = Str(details, "trialType");
            if (product.TryGetProperty("baseItem", out var baseItem) && baseItem.ValueKind == JsonValueKind.Object)
            {
                gameType = Str(baseItem, "gameType") ?? "";
                baseTitle = Str(baseItem, "title") ?? "";
            }
            if (product.TryGetProperty("gameProductUser", out var gpu) && gpu.ValueKind == JsonValueKind.Object &&
                gpu.TryGetProperty("ownershipMethods", out var oms) && oms.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in oms.EnumerateArray())
                {
                    if (m.ValueKind == JsonValueKind.String) ownership.Add(m.GetString()!);
                }
            }
        }

        return new OwnedGame(
            offerId, name, downloadable,
            gameType.Length == 0 ? null : gameType,
            baseTitle.Length == 0 ? null : baseTitle,
            slug.Length == 0 ? null : slug,
            status, ownership) { TrialType = trial };
    }
}
