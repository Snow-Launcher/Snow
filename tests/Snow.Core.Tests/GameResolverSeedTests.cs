using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class GameResolverSeedTests
{
    [Fact]
    public void A_steam_copy_found_by_store_slug_gets_the_known_game_id()
    {
        Assert.Equal("bf4", GameResolver.Seed(null, "battlefield-4", "battlefield-4").Alias);
        Assert.Equal("bfh", GameResolver.Seed(null, "Battlefield Hardline", null).Alias);
        Assert.Equal("bf3", GameResolver.Seed(null, "battlefield-3", null).Alias);
    }

    [Fact]
    public void A_known_game_and_an_unknown_slug_keep_their_ids()
    {
        Assert.Equal("bf3", GameResolver.Seed(KnownGames.Bf3, "bf3", "battlefield-3").Alias);
        Assert.Equal("mass-effect", GameResolver.Seed(null, "mass-effect", "mass-effect").Alias);
    }

    [Fact]
    public void A_steam_copy_counts_for_battlelog()
    {
        var owned = new[] { new Snow.Content.Library.OwnedGame("OFB-EAST:109552154", "Battlefield 4", true, "BASE_GAME", null, "battlefield-4", "ACTIVE", ["PURCHASE"]) };
        var others = new[]
        {
            new Snow.Content.Library.OtherStoreGame("Origin.OFR.50.0000999", "Battlefield Hardline", "", 0, "battlefield-hardline"),
            new Snow.Content.Library.OtherStoreGame("Origin.OFR.50.0000998", "Mass Effect", "", 0, "mass-effect"),
        };
        var candidates = GameResolver.BattlelogCandidates(owned, others);
        Assert.Equal(["bf4", "bfh"], candidates.Select(c => c.Known.Alias));
        Assert.Equal("Origin.OFR.50.0000999", candidates[1].OfferId);
    }
}
