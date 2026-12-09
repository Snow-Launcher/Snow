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
              { "offerId": "Origin.OFR.50.0000824", "displayName": "Criminal Activity", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "1031279" },
              { "offerId": "Origin.OFR.50.0000824", "displayName": "Criminal Activity", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "1031279" },
              { "offerId": "Origin.OFR.50.0000822", "displayName": "Premium", "displayType": "Expansion", "primaryMasterTitleId": "190312", "contentId": "" },
              { "offerId": "Origin.OFR.50.0000846", "displayName": "Battlefield Hardline", "displayType": "FullGame", "primaryMasterTitleId": "190312" },
              { "offerId": "Origin.OFR.50.0000512", "displayName": "Versatility", "displayType": "Addon", "primaryMasterTitleId": "190312" },
              { "offerId": "OFB-EAST:109552316", "displayName": "China Rising", "displayType": "Expansion", "primaryMasterTitleId": "76889", "contentId": "1010958" }
            ]
            """);
        var found = OtherStoreGames.Expansions(catalog, 190312);
        var dlc = Assert.Single(found);
        Assert.Equal("Origin.OFR.50.0000824", dlc.OfferId);
        Assert.Equal("Criminal Activity", dlc.Name);
        Assert.True(dlc.Downloadable);
    }
}
