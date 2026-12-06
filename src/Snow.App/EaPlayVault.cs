using Snow.Content.Library;

namespace Snow.App;

public sealed record VaultList(EaPlay? Membership, EaPlayTier Tier, IReadOnlyList<VaultGame> Games);

public enum VaultAddOutcome { Added, AlreadyInLibrary, NoMembership, Refused }

public sealed record VaultAdd(VaultAddOutcome Outcome, VaultGrant? Grant = null)
{
    public bool InLibrary => Outcome is VaultAddOutcome.Added or VaultAddOutcome.AlreadyInLibrary;

    public string Describe(string name) => Outcome switch
    {
        VaultAddOutcome.Added => $"Added {name} to your library.",
        VaultAddOutcome.AlreadyInLibrary => $"{name} is already in your library.",
        VaultAddOutcome.NoMembership => $"{name} needs an active EA Play membership.",
        _ => $"EA did not add {name}: {(Grant is { Errors.Count: > 0 } g ? string.Join(", ", g.Errors) : "no reason given")}.",
    };
}

public sealed class EaPlayVault(SnowSession session, EaPlayMembership membership)
{
    public async Task<VaultList> ListAsync(EaPlayTier? tier = null, CancellationToken cancellationToken = default)
    {
        var accountId = session.Store.GetActiveId() ?? throw new NotSignedInException();
        using var sal = await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
        var play = await membership.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        var chosen = tier ?? TierOf(play);
        var games = await new EaPlayCatalog(sal).GetAsync(chosen, cancellationToken).ConfigureAwait(false);
        var owned = await new EntitlementService(sal).GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);
        return new VaultList(play, chosen, EaPlayCatalog.MarkOwned(games, owned));
    }

    public async Task<IReadOnlyList<VaultGame>> CatalogAsync(EaPlayTier tier, CancellationToken cancellationToken = default)
    {
        using var sal = await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
        return await new EaPlayCatalog(sal).GetAsync(tier, cancellationToken).ConfigureAwait(false);
    }

    public async Task<VaultAdd> AddAsync(VaultGame game, CancellationToken cancellationToken = default)
    {
        var accountId = session.Store.GetActiveId() ?? throw new NotSignedInException();
        if (await membership.GetAsync(accountId, cancellationToken).ConfigureAwait(false) is null) return new VaultAdd(VaultAddOutcome.NoMembership);
        using var sal = await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
        var owned = await new EntitlementService(sal).GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);
        if (EaPlayCatalog.MarkOwned([game], owned)[0].InLibrary) return new VaultAdd(VaultAddOutcome.AlreadyInLibrary);
        var grant = await new EaPlayCatalog(sal).GrantAsync(game.OfferId, cancellationToken).ConfigureAwait(false);
        return new VaultAdd(grant.Success ? VaultAddOutcome.Added : VaultAddOutcome.Refused, grant);
    }

    public static EaPlayTier TierOf(EaPlay? play) =>
        play?.Level.Equals("PRO", StringComparison.OrdinalIgnoreCase) == true ? EaPlayTier.Pro : EaPlayTier.Standard;

    public static IReadOnlyList<VaultGame> ToShow(bool enabled, EaPlay? membership, EaPlayTier catalogTier, IEnumerable<VaultGame> catalog,
        IEnumerable<string> librarySlugs)
    {
        if (!enabled || membership is null || TierOf(membership) != catalogTier) return [];
        var have = librarySlugs.Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return catalog.Where(g => !g.InLibrary && !have.Contains(g.Slug))
            .GroupBy(g => g.Slug, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => x.Name.Length).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
