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
    }

    [Fact]
    public void A_known_game_and_an_unknown_slug_keep_their_ids()
    {
        Assert.Equal("bf3", GameResolver.Seed(KnownGames.Bf3, "bf3", "battlefield-3").Alias);
        Assert.Equal("mass-effect", GameResolver.Seed(null, "mass-effect", "mass-effect").Alias);
    }
}
