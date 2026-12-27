using System.Text.Json;
using Snow.App;
using Snow.Content.Library;

namespace Snow.Core.Tests;

public class EaPlayCatalogTests
{
    private const string Games = """
        {"games":{"items":[
          {"slug":"dead-space","title":"Dead Space™",
           "packArt":{"aspect9x16Image":{"path":"https://app-images.ea.com/x/dead-space-packart-9x16.jpg"}},
           "keyArt":{"aspect16x9Image":{"path":"https://app-images.ea.com/x/dead-space-keyart-16x9.jpg"}},
           "products":{"items":[
             {"name":"Dead Space EA Play Pro Edition","originOfferId":"Origin.OFR.50.0005095","availableInSubscription":[{"slug":"origin-access-premier"}],"trialDetails":null},
             {"name":"Dead Space™","originOfferId":"Origin.OFR.50.0004532","availableInSubscription":[{"slug":"origin-access-basic"}],"trialDetails":null},
             {"name":"Dead Space™ Digital Deluxe Edition","originOfferId":"Origin.OFR.50.0005100","availableInSubscription":[],"trialDetails":null}]}},
          {"slug":"a-way-out","title":"A Way Out","packArt":null,"keyArt":null,
           "products":{"items":[
             {"name":"A Way Out","originOfferId":"Origin.OFR.50.0002487","availableInSubscription":[],"trialDetails":null},
             {"name":"A Way Out","originOfferId":"Origin.OFR.50.0002493","availableInSubscription":[{"slug":"origin-access-basic"}],"trialDetails":{"trialType":"OPEN_TRIAL"}},
             {"name":"A Way Out\n","originOfferId":"Origin.OFR.50.0001900","availableInSubscription":[{"slug":"origin-access-basic"},{"slug":"origin-access-premier"}],"trialDetails":null}]}},
          {"slug":"apex-legends","title":"Apex Legends","products":{"items":[{"name":"Apex Legends","originOfferId":"Origin.OFR.50.0002694","availableInSubscription":[],"trialDetails":null}]}}]}}
        """;

    [Fact]
    public void Search_slugs_are_read_once_each()
    {
        using var doc = JsonDocument.Parse("""{"gameSearch":{"items":[{"slug":"a-way-out"},{"slug":"battlefield-4"},{"slug":"a-way-out"},{"slug":""}]}}""");

        Assert.Equal(["a-way-out", "battlefield-4"], EaPlayCatalog.ReadSlugs(doc.RootElement));
    }

    [Fact]
    public void Only_the_offers_of_the_tier_count_and_trials_are_left_out()
    {
        using var doc = JsonDocument.Parse(Games);

        var games = EaPlayCatalog.ReadGames(doc.RootElement, EaPlayCatalog.TierSlug(EaPlayTier.Standard));

        Assert.Collection(games,
            g =>
            {
                Assert.Equal(("Dead Space™", "Origin.OFR.50.0004532", "dead-space"), (g.Name, g.OfferId, g.Slug));
                Assert.Equal("https://app-images.ea.com/x/dead-space-packart-9x16.jpg", g.PackArt);
                Assert.Equal("https://app-images.ea.com/x/dead-space-keyart-16x9.jpg", g.KeyArt);
            },
            g =>
            {
                Assert.Equal(("A Way Out", "Origin.OFR.50.0001900"), (g.Name, g.OfferId));
                Assert.Null(g.PackArt);
            });
    }

    [Fact]
    public void Pro_gets_its_own_editions()
    {
        using var doc = JsonDocument.Parse(Games);

        var offers = EaPlayCatalog.ReadGames(doc.RootElement, EaPlayCatalog.TierSlug(EaPlayTier.Pro)).Select(g => g.OfferId);

        Assert.Equal(["Origin.OFR.50.0005095", "Origin.OFR.50.0001900"], offers);
    }

    [Fact]
    public void A_game_is_in_the_library_by_its_offer_or_by_a_bought_copy_of_the_same_game()
    {
        var vault = new[]
        {
            new VaultGame("Battlefield 4", "OFB-EAST:109552316", "battlefield-4", null, null),
            new VaultGame("The Sims™ 4 EA Play Edition", "SIMS4.OFF.SOLP.0x000000000001DD39", "the-sims-4", null, null),
            new VaultGame("A Way Out", "Origin.OFR.50.0001900", "a-way-out", null, null),
        };
        var owned = new[]
        {
            new OwnedGame("OFB-EAST:109552154", "Battlefield 4", true, "BASE_GAME", null, "battlefield-4", "ACTIVE", ["PURCHASE"]),
            new OwnedGame("SIMS4.OFF.SOLP.0x000000000001DD39", "The Sims 4", true, "BASE_GAME", null, null, "ACTIVE", [OwnedGame.VaultMethod]),
        };

        var marked = EaPlayCatalog.MarkOwned(vault, owned);

        Assert.Equal([true, true, false], marked.Select(g => g.InLibrary));
    }

    [Fact]
    public void A_catalog_saved_before_packages_were_marked_is_not_used()
    {
        const string Old = """[{"Name":"Battlefield™ 6 Standard Edition","OfferId":"Origin.OFR.50.0005923","Slug":"santiago","PackArt":null,"KeyArt":null,"InLibrary":false}]""";
        VaultGame[] games = [new("A Way Out", "A", "a-way-out", null, null), new("Battlefield™ 6 Standard Edition", "B", "santiago", null, null, false, "Battlefield™ 6")];

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<List<VaultGame>>(Old));
        Assert.Equal(games, JsonSerializer.Deserialize<List<VaultGame>>(JsonSerializer.Serialize(games)));
    }

    [Fact]
    public void A_package_without_its_own_download_is_in_the_library_when_its_game_is()
    {
        using var doc = JsonDocument.Parse("""
            [
              { "offerId": "Origin.OFR.50.0005923", "contentId": "", "displayName": "Battlefield™ 6" },
              { "offerId": "DR:102427200", "contentId": "1002980", "displayName": "Dead Space™" },
              { "offerId": "NO.NAME", "contentId": null, "displayName": "" },
              null
            ]
            """);
        var vault = new[]
        {
            new VaultGame("Battlefield™ 6 Standard Edition", "Origin.OFR.50.0005923", "santiago", null, null),
            new VaultGame("Dead Space™", "DR:102427200", "dead-space-classic", null, null),
        };
        var owned = new[]
        {
            new OwnedGame("Origin.OFR.50.0005511", "Battlefield™ 6", true, "BASE_GAME", null, "glacier", "ACTIVE", [OwnedGame.VaultMethod]),
            new OwnedGame("Origin.OFR.50.0004532", "Dead Space™", true, "BASE_GAME", null, "dead-space", "ACTIVE", [OwnedGame.VaultMethod]),
        };

        var marked = EaPlayCatalog.MarkOwned(EaPlayCatalog.MarkPackages(vault, EaPlayCatalog.ReadPackages(doc.RootElement)), owned);

        Assert.Equal([true, false], marked.Select(g => g.InLibrary));
    }

    [Theory]
    [InlineData("a-way-out")]
    [InlineData("A Way Out")]
    [InlineData("origin.ofr.50.0001900")]
    public void A_vault_game_matches_its_slug_name_or_offer(string query) =>
        Assert.True(new VaultGame("A Way Out", "Origin.OFR.50.0001900", "a-way-out", null, null).Matches(query));

    [Fact]
    public void A_refused_grant_names_the_reason()
    {
        using var doc = JsonDocument.Parse("""
            {"grantEntitlement":{"success":false,"entitledOfferIds":[],"entitlementType":null,
             "errors":[{"__typename":"GrantEntitlementNotFreeOrNoAppropriateSubscriptionError"}]}}
            """);

        var grant = EaPlayCatalog.ReadGrant(doc.RootElement);

        Assert.False(grant.Success);
        Assert.Equal(["GrantEntitlementNotFreeOrNoAppropriateSubscriptionError"], grant.Errors);
    }

    [Fact]
    public void A_missing_grant_answer_is_a_failure() =>
        Assert.False(EaPlayCatalog.ReadGrant(JsonDocument.Parse("{}").RootElement).Success);

    [Fact]
    public void Pro_members_see_the_pro_catalog()
    {
        Assert.Equal(EaPlayTier.Pro, EaPlayVault.TierOf(new EaPlay("PRO", DateTimeOffset.MaxValue, true)));
        Assert.Equal(EaPlayTier.Standard, EaPlayVault.TierOf(new EaPlay("STANDARD", DateTimeOffset.MaxValue, true)));
        Assert.Equal(EaPlayTier.Standard, EaPlayVault.TierOf(null));
    }
}
