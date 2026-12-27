using System.Text.Json;
using Snow.Content.Library;

namespace Snow.Core.Tests;

public class SharedBattlefieldTests
{
    private static readonly VaultGame Package = new("Battlefield™ 6 Standard Edition", "Origin.OFR.50.0005923", "santiago", null, null, false, "Battlefield™ 6");
    private static readonly OwnedGame Bf4 = Game("OFB-EAST:109552154", "Battlefield 4", "battlefield-4", "PURCHASE");
    private static readonly OwnedGame Shared = Game("Origin.OFR.50.0005511", "Battlefield™ 6", "glacier", OwnedGame.VaultMethod);
    private static readonly OwnedGame Multiplayer = Game("Origin.OFR.50.0005606", "Battlefield™ 6 Multiplayer", "multiplayer-content", OwnedGame.VaultMethod);
    private static readonly OwnedGame Redsec = Game("Origin.OFR.50.0005605", "Battlefield™ REDSEC\n", "granite-content", OwnedGame.VaultMethod);

    private static OwnedGame Game(string offerId, string name, string slug, string method) => new(offerId, name, true, null, null, slug, "ACTIVE", [method]);

    [Fact]
    public void Both_games_show_when_both_are_owned()
    {
        var games = SharedBattlefield.Split([Bf4, Shared], [Multiplayer, Redsec]);

        Assert.Equal(["Battlefield 4", "Battlefield™ 6", "Battlefield™ REDSEC"], games.Select(g => g.Name));
        Assert.Equal([null, null, "granite"], games.Select(g => g.StoreSlug));
        Assert.Equal([false, true, false], games.Select(g => g.IsVault));
        Assert.Equal(games[1].OfferId, games[2].OfferId);
        Assert.Equal([true, false, false], games.Select(g => g.IsBought));
        Assert.True(EaPlayCatalog.MarkOwned([Package], games)[0].InLibrary);
    }

    [Fact]
    public void Only_REDSEC_leaves_Battlefield_6_to_be_added()
    {
        var games = SharedBattlefield.Split([Shared], [Redsec]);

        Assert.Equal("Battlefield™ REDSEC", Assert.Single(games).Name);
        Assert.False(EaPlayCatalog.MarkOwned([Package], games)[0].InLibrary);
    }

    [Fact]
    public void Without_REDSEC_the_list_stays_as_it_is()
    {
        Assert.Equal([Shared], SharedBattlefield.Split([Shared], [Multiplayer]));
        Assert.Equal([Shared], SharedBattlefield.Split([Shared], []));
        Assert.Equal([Bf4], SharedBattlefield.Split([Bf4], [Redsec]));
    }

    [Theory]
    [InlineData("""{"trialType":"PLAY_FIRST_TRIAL"}""", true)]
    [InlineData("""{"trialType":"UNGATED_TRIAL"}""", false)]
    [InlineData("null", false)]
    public void Only_a_Play_First_trial_is_an_EA_Play_trial(string details, bool trial)
    {
        var page = """{"me":{"ownedGameProducts":{"next":null,"items":[{"originOfferId":"A","product":{"name":"A","gameSlug":"a","trialDetails":""" + details + "}}]}}}";

        Assert.Equal(trial, Assert.Single(EntitlementService.ReadPage(JsonDocument.Parse(page).RootElement).Items).IsEaPlayTrial);
    }

    [Fact]
    public void A_full_copy_comes_before_a_trial()
    {
        var trial = Bf4 with { OfferId = "trial", TrialType = OwnedGame.PlayFirstTrial };

        Assert.Equal([Shared, trial], OwnedGame.OwnedFirst([trial, Shared]));
    }
}
