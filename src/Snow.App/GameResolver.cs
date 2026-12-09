using Snow.Content.Library;
using Snow.Core.Game;
using Snow.LocalServer.Battlelog;

namespace Snow.App;

public sealed record OwnedGameMatch(OwnedGame? Game, IReadOnlyList<OwnedGame> Candidates);

public sealed class GameResolver
{
    private readonly SnowSession _session;

    public GameResolver(SnowSession session) => _session = session;

    public static bool HasBattlelogJoin(string alias) => alias is "bf3" or "bf4" or "bfh";

    public static string NormalizeOffer(string offer)
    {
        var at = offer.IndexOf('@');
        return (at >= 0 ? offer[..at] : offer).Trim();
    }

    public static string NormalizeKey(string query) => query.Trim().ToLowerInvariant().Replace(' ', '-');

    public static GameProfile BuildProfile(KnownGame kg, GameCatalogEntry e)
    {
        var bl = BattlelogGames.ByMasterTitleId(e.MasterTitleId);
        return new GameProfile(
            Id: kg.Alias,
            DisplayName: e.DisplayName.Length > 0 ? e.DisplayName : kg.Slug,
            ExecutableName: e.ExecutableName,
            RegistryKey: e.RegistryKey,
            RegistryKeyFallback: e.RegistryKey,
            RegistryValue: e.RegistryValue,
            ContentId: e.ContentId,
            PipeName: bl?.PipeName ?? "",
            ProcessName: Path.GetFileNameWithoutExtension(e.ExecutableName))
        {
            BattlelogTag = bl?.Tag ?? "",
            MasterTitleId = e.MasterTitleId,
            GameSlug = kg.Slug,
            OfferId = e.OfferId,
            InstallFolder = e.InstallationDirectory,
            ExecutePathOverride = e.ExecutePathOverride ?? "",
        };
    }

    public static OwnedGameMatch FindOwned(IReadOnlyList<OwnedGame> owned, string query)
    {
        var exact = OwnedGame.OwnedFirst(owned.Where(g => string.Equals(g.GameSlug, query, StringComparison.OrdinalIgnoreCase)));
        if (exact.Count > 0) return new OwnedGameMatch(exact[0], exact);

        static string Loose(string? s) => (s ?? "").Replace(" ", "").Replace("-", "").ToLowerInvariant();
        var q = Loose(query);
        if (q.Length == 0) return new OwnedGameMatch(null, Array.Empty<OwnedGame>());
        var hits = owned.Where(g => Loose(g.GameSlug).Contains(q) || Loose(g.Name).Contains(q)).ToList();
        return new OwnedGameMatch(hits.Count == 1 ? hits[0] : null, hits);
    }

    private static string Loose(string? s) =>
        (s ?? "").Replace("™", "").Replace("®", "").Replace(" ", "").Replace("-", "").ToLowerInvariant();

    private static bool IsExact(OtherStoreGame game, string query) =>
        game.Matches(query) || Loose(game.Name) == Loose(query);

    private static readonly TimeSpan CatalogFreshFor = TimeSpan.FromDays(1);

    public async Task<GameProfile?> ResolveAsync(string query, IReporter? reporter = null, CancellationToken cancellationToken = default)
    {
        var kg = KnownGames.ByAlias(query);
        var cacheKey = kg?.Alias ?? NormalizeKey(query);
        if (GameCatalogCache.LoadFresh(cacheKey, CatalogFreshFor) is { } fresh)
            return BuildProfile(kg ?? new KnownGame(query, NormalizeKey(query)), fresh);

        GameCatalogEntry? entry = null;
        string? slug = kg?.Slug;
        try
        {
            using var sal = await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false);
            if (sal is not null)
            {
                var content = new GameCatalog(new ContentService(sal));
                var owned = await new EntitlementService(sal).GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);

                OwnedGame? g = null;
                OtherStoreGame? other = null;
                if (kg is not null)
                    g = OwnedGame.OwnedFirst(owned).FirstOrDefault(x => string.Equals(x.GameSlug, kg.Slug, StringComparison.OrdinalIgnoreCase));
                else
                {
                    var match = FindOwned(owned, query);
                    var exactOwned = match.Game is { } m && string.Equals(m.GameSlug, query, StringComparison.OrdinalIgnoreCase);
                    if (exactOwned) g = match.Game;
                    else
                    {
                        IReadOnlyList<OtherStoreGame> others;
                        try { others = await OtherStoreGames.FindAsync(sal, owned, cancellationToken).ConfigureAwait(false); }
                        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                        {
                            Fallback.Report(reporter, "Looking up games bought in other stores", ex);
                            others = Array.Empty<OtherStoreGame>();
                        }
                        other = others.FirstOrDefault(o => IsExact(o, query));
                        if (other is null)
                        {
                            var looseOthers = others.Where(o => Loose(o.Name).Contains(Loose(query)) || Loose(o.Slug).Contains(Loose(query))).ToList();
                            var hits = match.Candidates.Count + looseOthers.Count;
                            if (hits == 1) { g = match.Game; other = looseOthers.FirstOrDefault(); }
                            else if (hits > 1 && reporter is not null)
                            {
                                reporter.Warn($"'{query}' matches several owned games - be more specific:");
                                foreach (var h in match.Candidates) reporter.Warn($"  {h.Name}   (slug: {h.GameSlug})");
                                foreach (var h in looseOthers) reporter.Warn($"  {h.Name}   (slug: {h.Slug}, bought on Steam)");
                            }
                        }
                    }
                }

                if (other is not null)
                {
                    slug = other.Slug;
                    entry = await content.ResolveAsync(other.OfferId, cancellationToken).ConfigureAwait(false);
                    if (entry is not null && entry.DisplayName.Length == 0) entry = entry with { DisplayName = other.Name };
                }
                else if (g is not null)
                {
                    slug = g.GameSlug ?? slug;
                    entry = await content.ResolveAsync(g.OfferId, cancellationToken).ConfigureAwait(false);
                    if (entry is not null && entry.DisplayName.Length == 0) entry = entry with { DisplayName = g.Name };
                }
                else if (kg?.EntitlementGroup is not null)
                {
                    var ents = await new SdkEntitlementsService(sal).GetAsync(kg.EntitlementGroup, cancellationToken).ConfigureAwait(false);
                    var offerId = (ents.FirstOrDefault(e => e.EntitlementTag == "ONLINE_ACCESS") ?? (ents.Count > 0 ? ents[0] : null))?.ItemId;
                    if (!string.IsNullOrEmpty(offerId))
                        entry = await content.ResolveAsync(offerId, cancellationToken).ConfigureAwait(false);
                }

                if (entry is not null && GameCatalogCache.Save(cacheKey, entry) is { } saveProblem) reporter?.Warn(saveProblem);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, $"Resolving '{query}' from EA's catalog", ex); }

        entry ??= GameCatalogCache.Load(cacheKey);
        if (entry is null) return null;

        return BuildProfile(Seed(kg, query, slug), entry);
    }

    public static KnownGame Seed(KnownGame? known, string query, string? slug) =>
        known ?? KnownGames.BySlug(slug) ?? KnownGames.BySlug(NormalizeKey(query)) ?? new KnownGame(query, slug ?? NormalizeKey(query));

    public async Task<Dictionary<string, GameProfile>> ResolveOwnedAsync(IEnumerable<OwnedGame> owned, IReporter? reporter,
        CancellationToken cancellationToken = default)
    {
        var profiles = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
        using var sal = await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false);
        var catalog = sal is null ? null : new GameCatalog(new ContentService(sal));
        foreach (var g in OwnedGame.OwnedFirst(owned))
        {
            if (string.IsNullOrEmpty(g.GameSlug) || profiles.ContainsKey(g.GameSlug)) continue;
            var kg = KnownGames.BySlug(g.GameSlug) ?? new KnownGame(g.GameSlug, g.GameSlug);
            if (GameCatalogCache.LoadFresh(kg.Alias, CatalogFreshFor) is { } fresh)
            {
                profiles[g.GameSlug] = BuildProfile(kg, fresh.DisplayName.Length == 0 ? fresh with { DisplayName = g.Name } : fresh);
                continue;
            }
            GameCatalogEntry? entry = null;
            try
            {
                if (catalog is not null) entry = await catalog.ResolveAsync(g.OfferId, cancellationToken).ConfigureAwait(false);
                if (entry is not null)
                {
                    if (entry.DisplayName.Length == 0) entry = entry with { DisplayName = g.Name };
                    if (GameCatalogCache.Save(kg.Alias, entry) is { } saveProblem) reporter?.Warn(saveProblem);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, $"Resolving {g.Name} from EA's catalog", ex); }
            entry ??= GameCatalogCache.Load(kg.Alias);
            if (entry is not null) profiles[g.GameSlug] = BuildProfile(kg, entry);
        }
        return profiles;
    }

    public async Task<Dictionary<string, GameProfile>> BuildBattlelogMapAsync(IReporter reporter, CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var sal = await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false);
            if (sal is not null)
            {
                var owned = await new EntitlementService(sal).GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);
                var catalog = new GameCatalog(new ContentService(sal));
                IReadOnlyList<OtherStoreGame> others;
                try { others = await OtherStoreGames.FindAsync(sal, owned, cancellationToken).ConfigureAwait(false); }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    reporter.Warn($"Could not look up games bought in other stores, so Battlelog only sees games bought from EA ({ex.Message}).");
                    others = Array.Empty<OtherStoreGame>();
                }
                var known = BattlelogCandidates(owned, others);
                var byAlias = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
                var entries = await Task.WhenAll(known.Select(x => catalog.ResolveAsync(x.OfferId, cancellationToken))).ConfigureAwait(false);
                for (var i = 0; i < known.Count; i++)
                {
                    var (offerId, name, kg) = known[i];
                    if (byAlias.TryGetValue(kg.Alias, out var first))
                    {
                        map.TryAdd(NormalizeOffer(offerId), first);
                        continue;
                    }
                    var e = entries[i];
                    if (e is null) continue;
                    if (e.DisplayName.Length == 0) e = e with { DisplayName = name };
                    if (GameCatalogCache.Save(kg.Alias, e) is { } saveProblem) reporter.Warn(saveProblem);
                    var profile = BuildProfile(kg, e);
                    byAlias[kg.Alias] = profile;
                    map[NormalizeOffer(offerId)] = profile;
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"Could not resolve owned games from the catalog ({ex.Message}).");
        }
        return map;
    }

    internal static List<(string OfferId, string Name, KnownGame Known)> BattlelogCandidates(IEnumerable<OwnedGame> owned, IEnumerable<OtherStoreGame> others) =>
        OwnedGame.OwnedFirst(owned).Select(g => (g.OfferId, g.Name, Known: KnownGames.BySlug(g.GameSlug)))
            .Concat(others.Select(o => (o.OfferId, o.Name, Known: KnownGames.BySlug(o.Slug))))
            .Where(x => x.Known is not null)
            .Select(x => (x.OfferId, x.Name, x.Known!))
            .ToList();
}
