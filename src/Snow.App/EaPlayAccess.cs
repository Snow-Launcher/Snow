using Snow.Content.Library;

namespace Snow.App;

public static class EaPlayAccess
{
    public const string Tag = "EA Play";

    public const string TrialTag = "EA Play trial";

    public const string EndedStatus = "EA Play ended";

    public const string EndedReason = "Your EA Play membership has ended. Renew it, or buy the game, to play it.";

    public static string? TagOf(OwnedGame game, bool ended)
    {
        if (game.IsEaPlayTrial) return TrialTag;
        if (!game.IsVault) return null;
        return ended || !game.IsEntitled ? EndedStatus : Tag;
    }

    public static bool OnlyThroughEaPlay(IEnumerable<OwnedGame> offersOfOneGame)
    {
        var offers = offersOfOneGame.ToList();
        return offers.Count > 0 && offers.All(g => g.IsVault);
    }

    public static bool Ended(DateTimeOffset? until, DateTimeOffset now) => until is not { } end || end <= now;

    public static DateTimeOffset? Until(IEnumerable<OwnedGame> vaultOffers, EaPlay? membership) =>
        membership is not null && vaultOffers.Any(g => g.IsVault && g.IsEntitled) ? membership.End : null;
}
