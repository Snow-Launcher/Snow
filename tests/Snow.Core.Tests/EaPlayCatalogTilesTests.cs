using Snow.App;
using Snow.Content.Library;

namespace Snow.Core.Tests;

public class EaPlayCatalogTilesTests
{
    private static readonly EaPlay Standard = new("STANDARD", DateTimeOffset.UtcNow.AddDays(20), true);
    private static readonly EaPlay Pro = new("PRO", DateTimeOffset.UtcNow.AddDays(20), true);

    private static readonly VaultGame[] Catalog =
    [
        new("Dead Space", "Origin.OFR.50.0004532", "dead-space", null, null),
        new("A Way Out", "Origin.OFR.50.0001900", "a-way-out", null, null),
        new("Battlefield 4", "OFB-EAST:109552316", "battlefield-4", null, null),
        new("Mass Effect", "Origin.OFR.50.0000001", "mass-effect", null, null, InLibrary: true),
    ];

    [Fact]
    public void Nothing_shows_while_the_setting_is_off()
    {
        Assert.Empty(EaPlayVault.ToShow(false, Standard, EaPlayTier.Standard, Catalog, [], []));
    }

    [Fact]
    public void Nothing_shows_without_a_membership()
    {
        Assert.Empty(EaPlayVault.ToShow(true, null, EaPlayTier.Standard, Catalog, [], []));
    }

    [Fact]
    public void Only_the_catalog_of_the_accounts_tier_shows()
    {
        Assert.Empty(EaPlayVault.ToShow(true, Pro, EaPlayTier.Standard, Catalog, [], []));
        Assert.Empty(EaPlayVault.ToShow(true, Standard, EaPlayTier.Pro, Catalog, [], []));
        Assert.Equal(3, EaPlayVault.ToShow(true, Pro, EaPlayTier.Pro, Catalog, [], []).Count);
    }

    [Fact]
    public void Games_already_in_the_library_are_left_out()
    {
        var shown = EaPlayVault.ToShow(true, Standard, EaPlayTier.Standard, Catalog, ["BATTLEFIELD-4", ""], []);
        Assert.Equal(["A Way Out", "Dead Space"], shown.Select(g => g.Name));
    }

    [Fact]
    public void One_tile_per_game_with_the_plainest_offer()
    {
        VaultGame[] catalog =
        [
            new("Dead Space Deluxe", "Origin.OFR.50.0005100", "dead-space", null, null),
            new("Dead Space", "Origin.OFR.50.0004532", "dead-space", null, null),
        ];
        var shown = Assert.Single(EaPlayVault.ToShow(true, Standard, EaPlayTier.Standard, catalog, [], []));
        Assert.Equal("Origin.OFR.50.0004532", shown.OfferId);
    }

    [Fact]
    public void A_package_of_a_game_in_the_library_is_left_out()
    {
        VaultGame[] catalog = [new("Battlefield™ 6 Standard Edition", "Origin.OFR.50.0005923", "santiago", null, null, PackageOf: "Battlefield™ 6")];
        Assert.Empty(EaPlayVault.ToShow(true, Standard, EaPlayTier.Standard, catalog, ["glacier"], ["Battlefield™ 6"]));
        Assert.Single(EaPlayVault.ToShow(true, Standard, EaPlayTier.Standard, catalog, ["battlefield-2042"], ["Battlefield™ 2042"]));
    }

    [Fact]
    public void Another_game_with_the_same_name_still_shows()
    {
        VaultGame[] catalog = [new("Dead Space™", "DR:102427200", "dead-space-classic", null, null)];
        Assert.Single(EaPlayVault.ToShow(true, Standard, EaPlayTier.Standard, catalog, ["dead-space"], ["Dead Space™"]));
    }

    [Fact]
    public void Add_results_read_plainly()
    {
        Assert.Equal("Added Dead Space to your library.", new VaultAdd(VaultAddOutcome.Added).Describe("Dead Space"));
        Assert.True(new VaultAdd(VaultAddOutcome.AlreadyInLibrary).InLibrary);
        Assert.False(new VaultAdd(VaultAddOutcome.NoMembership).InLibrary);
        var refused = new VaultAdd(VaultAddOutcome.Refused, new VaultGrant(false, [], null, ["GrantEntitlementNotQualifiedError"]));
        Assert.Equal("EA did not add Dead Space: GrantEntitlementNotQualifiedError.", refused.Describe("Dead Space"));
    }
}
