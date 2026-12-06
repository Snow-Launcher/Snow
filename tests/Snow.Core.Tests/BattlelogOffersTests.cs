using System.Text.Json;
using Snow.App;
using Snow.Core.Game;
using Snow.LocalServer.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class BattlelogOffersTests
{
    private static readonly GameProfile Bf4 = new("bf4", "Battlefield 4", "", "", "", "", "1007077", "", "") { MasterTitleId = 76889 };

    [Fact]
    public void EveryOwnedEditionIsOfferedWithAndWithoutTheSubscriptionSuffix()
    {
        var offers = BattlelogOffers.Build([("OFB-EAST:109552154", Bf4), ("OFB-EAST:109552316", Bf4)], installed: true, []);

        Assert.Equal(["OFB-EAST:109552154", "OFB-EAST:109552154@subscription", "OFB-EAST:109552316", "OFB-EAST:109552316@subscription"],
            offers.Select(o => o.OfferId));
        Assert.All(offers, o => Assert.True(o.BaseGame && o.Installed));
    }

    [Fact]
    public void DlcsTellWhetherTheyAreInstalled()
    {
        var offers = BattlelogOffers.Build([("OFB-EAST:109552154", Bf4)], installed: true,
            [("OFB-EAST:109550763", "Battlefield 4 China Rising", true), ("OFB-EAST:109551120", "Battlefield 4 Final Stand", false)]);

        Assert.True(offers.Single(o => o.OfferId == "OFB-EAST:109550763").Installed);
        Assert.False(offers.Single(o => o.OfferId == "OFB-EAST:109551120").Installed);

        var notInstalled = BattlelogOffers.Build([("OFB-EAST:109552154", Bf4)], installed: false, [("OFB-EAST:109550763", "China Rising", true)]);
        Assert.All(notInstalled, o => Assert.False(o.Installed));
    }

    [Fact]
    public void StatusJsonHasTheFieldsBattlelogReads()
    {
        var json = BattlelogOffer.StatusJson(
            [new BattlelogOffer("OFB-EAST:109552154", "Battlefield 4", BaseGame: true, Installed: true, "1007077"),
             new BattlelogOffer("OFB-EAST:109550763", "China Rising", BaseGame: false, Installed: false)], playing: true);
        using var doc = JsonDocument.Parse(json);
        var offers = doc.RootElement.GetProperty("offers");

        Assert.Equal("BASE_GAME", offers[0].GetProperty("contentType").GetString());
        Assert.Equal("INSTALLED", offers[0].GetProperty("state").GetString());
        Assert.Equal("PLAYING", offers[0].GetProperty("playState").GetString());
        Assert.Equal("PDLC", offers[1].GetProperty("contentType").GetString());
        Assert.Equal("NOT_INSTALLED", offers[1].GetProperty("state").GetString());
        Assert.Equal("READY_TO_PLAY", offers[1].GetProperty("playState").GetString());
    }

    [Fact]
    public void UnknownTitlesGetOffersNotFound()
    {
        using var doc = JsonDocument.Parse(BattlelogOffer.NotFoundJson("181931"));
        Assert.Equal("OFFERS_NOT_FOUND", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void BaseGamesCarryTheInstalledVersionBecauseBattlelogSplitsIt()
    {
        var offers = BattlelogOffers.Build([("OFB-EAST:109552154", Bf4)], installed: true, [("OFB-EAST:109550763", "China Rising", true)], "1.8.2.48475");
        Assert.All(offers.Where(o => o.BaseGame), o => Assert.Equal("1.8.2.48475", o.Version));
        Assert.All(BattlelogOffers.Build([("OFB-EAST:109552154", Bf4)], installed: true, []), o => Assert.Contains('.', o.Version));

        var dir = Directory.CreateTempSubdirectory("snow-version-").FullName;
        try
        {
            Assert.Equal("1.0.0.0", BattlelogOffers.Version(dir));
            Snow.Core.Game.InstalledBuild.Record(dir, "build", "1.8.2.48475");
            Assert.Equal("1.8.2.48475", BattlelogOffers.Version(dir));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
