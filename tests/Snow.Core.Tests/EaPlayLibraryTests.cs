using System.Text.Json;
using Snow.App;
using Snow.Content.Library;

namespace Snow.Core.Tests;

public class EaPlayLibraryTests
{
    private const string CapturedPage = """
        {"me":{"ownedGameProducts":{"totalCount":4,"items":[
        {"originOfferId":"OFB-EAST:109552299","status":"ACTIVE","product":{"name":"The Sims™ 4","gameSlug":"the-sims-4","downloadable":true,"gameProductUser":{"ownershipMethods":["VAULT"],"status":"ACTIVE","initialEntitlementDate":"2026-12-02T22:11:00.000Z"}}},
        {"originOfferId":"Origin.OFR.50.0005072","status":"ACTIVE","product":{"name":"The Sims™ 4 EA Play Edition","gameSlug":"the-sims-4","downloadable":true,"gameProductUser":{"ownershipMethods":["VAULT"],"status":"ACTIVE","initialEntitlementDate":"2026-12-02T22:11:00.000Z"}}},
        {"originOfferId":"OFB-EAST:109552316","status":"ACTIVE","product":{"name":"Battlefield 4","gameSlug":"battlefield-4","downloadable":true,"gameProductUser":{"ownershipMethods":["VAULT"],"status":"ACTIVE","initialEntitlementDate":"2026-12-02T22:11:00.000Z"}}},
        {"originOfferId":"OFB-EAST:109552154","status":"ACTIVE","product":{"name":"Battlefield 4","gameSlug":"battlefield-4","downloadable":true,"gameProductUser":{"ownershipMethods":["ENTITLEMENT_GRANT"],"status":"ACTIVE","initialEntitlementDate":"2018-05-18T21:57:00.000Z"}}}
        ]}}}
        """;

    private static List<OwnedGame> Owned() => EntitlementService.ReadPage(JsonDocument.Parse(CapturedPage).RootElement).Items;

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 23, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Games_added_through_EA_Play_are_vault_games()
    {
        var owned = Owned();

        Assert.True(owned.Single(g => g.OfferId == "OFB-EAST:109552316").IsVault);
        Assert.False(owned.Single(g => g.OfferId == "OFB-EAST:109552154").IsVault);
        Assert.All(owned, g => Assert.True(g.IsEntitled));
    }

    [Fact]
    public void A_bought_copy_wins_over_the_EA_Play_copy_of_the_same_game()
    {
        var match = GameResolver.FindOwned(Owned(), "battlefield-4");

        Assert.Equal("OFB-EAST:109552154", match.Game?.OfferId);
    }

    [Fact]
    public void Two_EA_Play_editions_of_one_game_still_resolve()
    {
        var match = GameResolver.FindOwned(Owned(), "the-sims-4");

        Assert.Equal("the-sims-4", match.Game?.GameSlug);
    }

    [Fact]
    public void A_game_counts_as_EA_Play_only_when_no_offer_of_it_was_bought()
    {
        var owned = Owned();

        Assert.True(EaPlayAccess.OnlyThroughEaPlay(owned.Where(g => g.GameSlug == "the-sims-4")));
        Assert.False(EaPlayAccess.OnlyThroughEaPlay(owned.Where(g => g.GameSlug == "battlefield-4")));
    }

    [Fact]
    public void EA_Play_games_stay_playable_until_the_membership_ends()
    {
        var sims = Owned().Where(g => g.GameSlug == "the-sims-4").ToList();
        var membership = new EaPlay("STANDARD", new DateTimeOffset(2027, 1, 2, 22, 11, 38, TimeSpan.Zero), false);

        var until = EaPlayAccess.Until(sims, membership);

        Assert.Equal(membership.End, until);
        Assert.False(EaPlayAccess.Ended(until, Now));
        Assert.True(EaPlayAccess.Ended(until, membership.End.AddSeconds(1)));
    }

    [Fact]
    public void Without_a_membership_EA_Play_games_are_unavailable()
    {
        var sims = Owned().Where(g => g.GameSlug == "the-sims-4").ToList();

        Assert.True(EaPlayAccess.Ended(EaPlayAccess.Until(sims, null), Now));
    }

    [Fact]
    public void A_vault_entitlement_EA_has_disabled_gives_no_access()
    {
        var disabled = Owned().Where(g => g.GameSlug == "the-sims-4").Select(g => g with { Status = "DISABLED" }).ToList();
        var membership = new EaPlay("STANDARD", Now.AddDays(30), true);

        Assert.True(EaPlayAccess.Ended(EaPlayAccess.Until(disabled, membership), Now));
    }
}
