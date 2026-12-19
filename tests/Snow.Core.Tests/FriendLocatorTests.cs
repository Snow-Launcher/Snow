using Snow.App;
using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Core.Auth;

namespace Snow.Core.Tests;

public class FriendLocatorTests
{
    private static FriendPresence Presence(string? game, SnowPlay? snow = null) =>
        new("1", BasicPresence.Online, game, null, 3, "Client", DateTimeOffset.UtcNow, snow);

    [Theory]
    [InlineData("Battlefield 4", "bf4")]
    [InlineData("Battlefield 4 · Core #1 | Locker", "bf4")]
    [InlineData("Battlefield 3: Conquest on Caspian Border", "bf3")]
    [InlineData("Battlefield Hardline", "bfh")]
    [InlineData("The Sims 4", null)]
    [InlineData("with his cat", null)]
    public void GameOf_ReadsTheBattlelogGameFromTheStatus(string text, string? game) =>
        Assert.Equal(game, FriendLocator.GameOf(Presence(text)));

    [Fact]
    public void GameOf_PrefersSnowsOwnBlock() =>
        Assert.Equal("vu", FriendLocator.GameOf(Presence("Venice Unleashed · VU BFLAG", new SnowPlay("vu", "5ad59206"))));

    [Fact]
    public async Task Locate_TakesASnowFriendsServerFromTheirStatus()
    {
        var store = new AccountStore(Path.Combine(Path.GetTempPath(), "snow-test-" + Guid.NewGuid()));
        var locator = new FriendLocator(new SnowSession(store, new OAuthOptions()));
        var friend = new EaPlayer("42", null, "wastaLORD", null, null, "FRIEND", null);
        var play = new SnowPlay("bf4", "6bf4e283-2ba7-45e6-8b8f-56f1c7aa09e7", "Core #1", "783086198");

        var found = Assert.Single(await locator.LocateAsync(new[] { new FriendStatus(friend, Presence("Battlefield 4 · Core #1", play)) }, null));

        Assert.Equal(("bf4", "6bf4e283-2ba7-45e6-8b8f-56f1c7aa09e7", "783086198", "snow"), (found.Game, found.Server, found.PersonaId, found.Source));
    }

    [Fact]
    public void GravatarsComeFromTheComcenterFriends_InEitherShape()
    {
        var md5 = new string('a', 32);
        var friends = $"[{{\"username\":\"Tom\",\"gravatarMd5\":\"{md5}\"}},{{\"username\":\"Ann\",\"gravatarMd5\":\"short\"}}]";
        var withContext = "for(;;);{\"data\":{\"context\":{\"friendscomcenter\":" + friends + "}}}";
        var flat = "{\"data\":{\"friendscomcenter\":" + friends + "}}";

        Assert.Equal(new Dictionary<string, string> { ["tom"] = md5 }, FriendLocator.ReadGravatars(withContext));
        Assert.Equal(new Dictionary<string, string> { ["tom"] = md5 }, FriendLocator.ReadGravatars(flat));
        Assert.Empty(FriendLocator.ReadGravatars("""{"data":{"friendscomcenter":null}}"""));
        Assert.Empty(FriendLocator.ReadGravatars("""{"error":"x"}"""));
    }
}
