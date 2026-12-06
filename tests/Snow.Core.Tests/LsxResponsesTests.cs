using System.Xml.Linq;
using Snow.LocalServer.Lsx;
using Xunit;

namespace Snow.Core.Tests;

public class LsxResponsesTests
{
    [Fact]
    public void Presence_CarriesTheGamesOwnWords()
    {
        var xml = XElement.Parse(LsxResponses.Presence("7", "2486187038",
            new LsxPresence("INGAME", "Conquest on Siege of Shanghai", "CQ", "s1", "Battlefield 4", "OFB-EAST:109552154")));
        var r = xml.Element("Response")!.Element("GetPresenceResponse")!;
        Assert.Equal("7", (string?)xml.Element("Response")!.Attribute("id"));
        Assert.Equal(("INGAME", "Conquest on Siege of Shanghai", "Battlefield 4", "2486187038"),
            ((string?)r.Attribute("Presence"), (string?)r.Attribute("RichPresence"), (string?)r.Attribute("Title"), (string?)r.Attribute("UserId")));
    }

    [Fact]
    public void Friends_EscapesNamesAndListsEveryone()
    {
        var friends = new[]
        {
            new LsxFriend("1", "11", "Tom & \"Jerry\" <3", new LsxPresence("ONLINE")),
            new LsxFriend("2", "22", "wastaLORD", new LsxPresence("INGAME", "Battlefield 4")),
        };
        var list = XElement.Parse(LsxResponses.Friends("9", "QueryFriendsResponse", friends, null))
            .Descendants("Friend").ToList();
        Assert.Equal(2, list.Count);
        Assert.Equal("Tom & \"Jerry\" <3", (string?)list[0].Attribute("Persona"));
        Assert.All(list, f => Assert.Equal("MUTUAL", (string?)f.Attribute("State")));
        Assert.Equal("user:2", (string?)list[1].Attribute("AvatarId"));
    }

    [Fact]
    public void Friends_ForQueryPresenceOnlyTheAskedUsers()
    {
        var friends = new[] { new LsxFriend("1", "11", "a", new LsxPresence("ONLINE")), new LsxFriend("2", "22", "b", new LsxPresence("OFFLINE")) };
        var only = XElement.Parse(LsxResponses.Friends("3", "QueryPresenceResponse", friends, new HashSet<string> { "2" }))
            .Descendants("Friend").ToList();
        Assert.Equal("2", (string?)Assert.Single(only).Attribute("UserId"));
        Assert.Equal("NONE", (string?)only[0].Attribute("State"));
    }
}

public class AvatarPickTests
{
    private static System.Text.Json.JsonElement Data() => System.Text.Json.JsonDocument.Parse("""
        {"playerByPd":{"avatar":{"small":{"width":40,"height":40,"path":"s"},"medium":{"width":208,"height":208,"path":"m"},"large":{"width":416,"height":416,"path":"l"}}}}
        """).RootElement;

    [Theory]
    [InlineData(32, "s")]
    [InlineData(64, "m")]
    [InlineData(208, "m")]
    [InlineData(300, "l")]
    [InlineData(999, "l")]
    public void PicksTheSmallestThatIsBigEnough(int size, string expected) =>
        Assert.Equal(expected, Snow.Content.Social.AvatarCache.Pick(Data(), size));

    [Fact]
    public void NoAvatarIsNull() =>
        Assert.Null(Snow.Content.Social.AvatarCache.Pick(System.Text.Json.JsonDocument.Parse("""{"playerByPd":{"avatar":null}}""").RootElement, 64));

    [Fact]
    public void ImageResponseCarriesThePath()
    {
        var xml = XElement.Parse(LsxResponses.Image("5", "user:1", 64, 64, @"Z:\home\me\a.jpg"));
        var img = xml.Descendants("Image").Single();
        Assert.Equal(@"Z:\home\me\a.jpg", (string?)img.Attribute("ResourcePath"));
        Assert.Equal("0", (string?)xml.Descendants("QueryImageResponse").Single().Attribute("Result"));
    }
}

public class LsxProfileTests
{
    [Fact]
    public void ProfileCarriesTheRealIdAndTheCountrysCurrency()
    {
        var p = XElement.Parse(LsxResponses.Profile("4", "2486187038", "783086198", "Tom & Co", "DE", @"C:\users\me\AppData\Local\Origin\AvatarsCache\2486187038_medium.jpg")).Descendants("GetProfileResponse").Single();
        Assert.Equal(("2486187038", "783086198", "Tom & Co"), ((string?)p.Attribute("UserId"), (string?)p.Attribute("PersonaId"), (string?)p.Attribute("Persona")));
        Assert.Equal(("DE", "DE", "EUR"), ((string?)p.Attribute("Country"), (string?)p.Attribute("CommerceCountry"), (string?)p.Attribute("CommerceCurrency")));
        Assert.Equal(@"C:\users\me\AppData\Local\Origin\AvatarsCache\2486187038_medium.jpg", (string?)p.Attribute("AvatarId"));
    }

    [Theory]
    [InlineData("GB", "GBP")]
    [InlineData("US", "USD")]
    [InlineData("??", "USD")]
    public void Currencies(string country, string currency) => Assert.Equal(currency, LsxResponses.Currency(country));
}

public class LsxOffersTests
{
    [Fact]
    public void OffersFromSal()
    {
        var data = System.Text.Json.JsonDocument.Parse("""
            {"me":{"addonSearch":{"addonOffers":[
              {"offerId":"SIMS4.OFF.SOLP.0x1","displayName":"Outdoor Retreat","originDisplayType":"Expansion","isOwned":false,"userCanPurchase":true,
               "isPublished":true,"price":13.99,"listPrice":19.99,"displayPrice":"13,99 €","displayListPrice":"19,99 €","currency":"EUR","isDiscount":true},
              {"displayName":"no id"}]}}}
            """).RootElement;
        var o = Assert.Single(Snow.Content.Library.AddonOffers.Parse(data));
        Assert.Equal(("SIMS4.OFF.SOLP.0x1", "13.99", "19.99", "13,99 €", true, false), (o.OfferId, o.Price, o.ListPrice, o.DisplayPrice, o.Discounted, o.Owned));
    }

    [Fact]
    public void OffersResponse()
    {
        var xml = XElement.Parse(LsxResponses.Offers("8", new[]
        {
            new LsxOffer("X1", "Pack <1>", "Addon", null, true, false, false, null, "9.99", "9.99", "9,99 €", null, "EUR", false),
        }));
        Assert.Equal("Commerce", (string?)xml.Element("Response")!.Attribute("sender"));
        var offer = xml.Descendants("Offer").Single();
        Assert.Equal(("X1", "Pack <1>", "true", "9,99 €", "EUR"), ((string?)offer.Attribute("OfferId"), (string?)offer.Attribute("Name"),
            (string?)offer.Attribute("bIsOwned"), (string?)offer.Attribute("LocalizedPrice"), (string?)offer.Attribute("Currency")));
    }

    [Fact]
    public void Tokens_and_licenses_are_escaped_not_pasted()
    {
        var xml = XElement.Parse(LsxResponses.AuthCode("5", "a&b\"<c"));
        Assert.Equal("a&b\"<c", (string?)xml.Element("Response")!.Element("AuthCode")!.Attribute("value"));
        Assert.Equal("Utility", (string?)xml.Element("Response")!.Attribute("sender"));
    }

    [Fact]
    public void Handshake_is_an_event_then_a_response_with_the_same_id()
    {
        var challenge = XElement.Parse(LsxResponses.Challenge("k1")).Element("Event")!;
        Assert.Equal(("EALS", "k1"), ((string?)challenge.Attribute("sender"), (string?)challenge.Element("Challenge")!.Attribute("key")));

        var accepted = XElement.Parse(LsxResponses.ChallengeAccepted("3", "r1")).Element("Response")!;
        Assert.Equal(("3", "r1"), ((string?)accepted.Attribute("id"), (string?)accepted.Element("ChallengeAccepted")!.Attribute("response")));
    }

    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public void Offline_mode_is_connected_zero(bool online, string expected)
    {
        var state = XElement.Parse(LsxResponses.InternetConnectedState("1", online)).Descendants("InternetConnectedState").Single();
        Assert.Equal(expected, (string?)state.Attribute("connected"));
    }

    [Fact]
    public void Config_lists_every_service_the_ea_app_offers()
    {
        var services = XElement.Parse(LsxResponses.Config("1")).Descendants("Service").ToList();
        Assert.Equal(28, services.Count);
        Assert.Contains(services, s => (string?)s.Attribute("Name") == "EbisuSDK" && (string?)s.Attribute("Facility") == "PROGRESSIVE_INSTALLATION");
    }
}
