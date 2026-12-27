namespace Snow.Content.Library;

public static class SharedBattlefield
{
    private const string GameSlug = "glacier";
    private const string RedsecStoreSlug = "granite";
    private const string RedsecPart = "granite-content";
    private static readonly string[] FullGameParts = ["multiplayer-content", "single-player-content"];

    public static bool IsIn(IEnumerable<OwnedGame> owned) => owned.Any(IsShared);

    public static IReadOnlyList<OwnedGame> Split(IReadOnlyList<OwnedGame> owned, IReadOnlyList<OwnedGame> extraContent)
    {
        var full = extraContent.Where(e => FullGameParts.Contains(e.GameSlug, StringComparer.OrdinalIgnoreCase)).ToList();
        var redsec = extraContent.FirstOrDefault(e => string.Equals(e.GameSlug, RedsecPart, StringComparison.OrdinalIgnoreCase));
        if (redsec is null || owned.FirstOrDefault(IsShared) is not { } shared) return owned;

        var games = owned.Where(g => !IsShared(g)).ToList();
        if (full.Count > 0) games.Add(shared with { OwnershipMethods = full.SelectMany(p => p.OwnershipMethods).Distinct().ToList() });
        games.Add(shared with { Name = redsec.Name.Trim(), StoreSlug = RedsecStoreSlug, OwnershipMethods = [] });
        return games;
    }

    private static bool IsShared(OwnedGame game) => string.Equals(game.GameSlug, GameSlug, StringComparison.OrdinalIgnoreCase);
}
