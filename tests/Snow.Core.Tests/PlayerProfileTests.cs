using Snow.Content.Social;
using Xunit;

namespace Snow.Core.Tests;

public class PlayerProfileTests
{
    [Fact]
    public void OwnedEntriesAreSortedIntoGamesAddonsAndExtras()
    {
        var entries = new[]
        {
            new OwnedEntry("OFB-EAST:109546867", "Battlefield 4™", "battlefield-4"),
            new OwnedEntry("OFB-EAST:109546867", "Battlefield 4™", "battlefield-4"),
            new OwnedEntry("SIMS4.OFF.SOLP.1", "The Sims 4 Seasons", "the-sims-4-seasons"),
            new OwnedEntry("OFB-EAST:109552414", "The Sims 4", "the-sims-4"),
            new OwnedEntry("Origin.OFR.50.0003823", null, null),
            new OwnedEntry("OFB-EAST:109552735", null, null),
            new OwnedEntry("OFB-EAST:54863", null, null),
        };
        var catalog = new[]
        {
            new CatalogInfo("OFB-EAST:109546867", "Battlefield 4", "FullGame", 76889),
            new CatalogInfo("SIMS4.OFF.SOLP.1", "Seasons", "Addon", 55482),
            new CatalogInfo("OFB-EAST:109552414", "The Sims 4", "FullGame", 55482),
            new CatalogInfo("Origin.OFR.50.0003823", "Year 1 Catchup Pack", "Addon", 196216),
            new CatalogInfo("OFB-EAST:109552735", "Battlefield 4™ Beta (64-Bit Only)", "None", 76889),
            new CatalogInfo("OFB-EAST:54863", "", "None", 185519),
        };

        var items = PlayerProfileService.Classify(entries, catalog);

        Assert.Equal(["Battlefield 4", "The Sims 4"], items.Where(i => i.Kind == OwnedKind.Game).Select(i => i.Name));
        var addons = items.Where(i => i.Kind == OwnedKind.Addon).ToList();
        Assert.False(addons.Single(a => a.Name == "The Sims 4 Seasons").BaseGameElsewhere);
        Assert.True(addons.Single(a => a.Name == "Year 1 Catchup Pack").BaseGameElsewhere);
        Assert.Equal(["Battlefield 4 Beta (64-Bit Only)"], items.Where(i => i.Kind == OwnedKind.Extra).Select(i => i.Name));
    }

    [Fact]
    public void Two_offers_of_one_game_show_once_with_its_art()
    {
        var entries = new[]
        {
            new OwnedEntry("OFB-EAST:109552316", "Battlefield 4™ Digital Deluxe", "battlefield-4"),
            new OwnedEntry("OFB-EAST:109552299", "Battlefield 4™ Digital Deluxe", null),
        };
        var catalog = new[]
        {
            new CatalogInfo("OFB-EAST:109552316", "Battlefield 4 Digital Deluxe", "FullGame", 76889),
            new CatalogInfo("OFB-EAST:109552299", "Battlefield 4 Digital Deluxe", "FullGame", 76889),
        };

        var profile = new PlayerProfile(new EaPlayer("1", null, "x", null, null, null, null), 0, [], 0, PlayerProfileService.Classify(entries, catalog));

        var game = Assert.Single(profile.Games);
        Assert.Equal("battlefield-4", game.Slug);
    }
}
