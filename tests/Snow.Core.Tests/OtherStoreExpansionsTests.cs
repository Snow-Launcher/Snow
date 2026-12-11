using System.Text.Json;
using Snow.Content.Library;
using Xunit;

namespace Snow.Core.Tests;

public class OtherStoreExpansionsTests
{
    private static List<JsonElement> Catalog(string json) => JsonDocument.Parse(json).RootElement.EnumerateArray().ToList();

    [Fact]
    public void Only_downloadable_expansions_of_the_game_count()
    {
        var catalog = Catalog("""
            [
              { "offerId": "Origin.OFR.50.0000824", "displayName": "Criminal Activity", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "", "isDownloadable": true },
              { "offerId": "Origin.OFR.50.0000824", "displayName": "Criminal Activity", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "", "isDownloadable": true },
              { "offerId": "Origin.OFR.50.0000827", "displayName": "Getaway", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "", "isDownloadable": true },
              { "offerId": "Origin.OFR.50.0000822", "displayName": "Premium", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "", "isDownloadable": false },
              { "offerId": "Origin.OFR.50.0000846", "displayName": "Battlefield Hardline", "displayType": "FullGame", "primaryMasterTitleId": "190312" },
              { "offerId": "Origin.OFR.50.0000512", "displayName": "Versatility", "displayType": "Addon", "primaryMasterTitleId": "190312" },
              { "offerId": "OFB-EAST:109552316", "displayName": "China Rising", "displayType": "Expansion", "primaryMasterTitleId": "76889", "contentId": "1010958", "isDownloadable": true }
            ]
            """);
        var found = OtherStoreGames.Expansions(catalog, 190312);
        Assert.Equal(["Origin.OFR.50.0000824", "Origin.OFR.50.0000827"], found.Select(d => d.OfferId));
        Assert.Equal(["Criminal Activity", "Getaway"], found.Select(d => d.Name));
        Assert.All(found, d => Assert.True(d.Downloadable));
    }

    [Fact]
    public void The_free_bf4_maps_count_though_ea_calls_them_addons_but_unlocks_do_not()
    {
        var catalog = Catalog("""
            [
              { "offerId": "Origin.OFR.50.0000910", "displayName": "Night Operations", "displayType": "Addon", "primaryMasterTitleId": "76889", "contentId": "1031205", "isDownloadable": true },
              { "offerId": "OFB-EAST:1", "displayName": "Shortcut Kit", "displayType": "Addon", "primaryMasterTitleId": "76889", "isDownloadable": false },
              { "offerId": "OFB-EAST:109552154", "displayName": "Battlefield 4", "displayType": "FullGame", "primaryMasterTitleId": "76889", "isDownloadable": true }
            ]
            """);
        Assert.Equal("Origin.OFR.50.0000910", Assert.Single(OtherStoreGames.Expansions(catalog, 76889)).OfferId);
    }
}
