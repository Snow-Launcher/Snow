using Snow.Core.Game;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class GamesLayoutTests
{
    private const string Home = "/home/me";

    private static GamesLayout Layout(params string[] existing) => new(Home, existing.ToHashSet().Contains);

    private static readonly GameProfile Bf4 = new(
        Id: "bf4", DisplayName: "Battlefield 4", ExecutableName: "bf4.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 4", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 4",
        RegistryValue: "Install Dir", ContentId: "76889", PipeName: "", ProcessName: "bf4");

    [LinuxOnlyFact]
    public void A_new_setup_puts_games_in_Games_Snow_and_each_runners_prefix_under_Prefixes()
    {
        var layout = Layout();

        Assert.Equal("/home/me/Games/Snow", layout.GamesDir);
        Assert.Equal("/home/me/Games/Snow/Prefixes/wine", layout.DefaultPrefix(WineRunner.Wine));
        Assert.Equal("/home/me/Games/Snow/Prefixes/proton", layout.DefaultPrefix(WineRunner.Proton));
        Assert.Equal("/home/me/Games/Snow/Prefixes/umu", layout.DefaultPrefix(WineRunner.Umu));
        Assert.Equal("/home/me/Games/Snow/Prefixes/bf4", layout.GamePrefix("bf4"));
        Assert.Empty(layout.OldPrefixesInUse());
    }

    [LinuxOnlyFact]
    public void An_old_wine_prefix_in_Games_Snow_keeps_the_old_layout_and_games_inside_the_prefix()
    {
        var layout = Layout("/home/me/Games/Snow/system.reg");

        Assert.Null(layout.GamesDir);
        Assert.Equal("/home/me/Games/Snow", layout.DefaultPrefix(WineRunner.Wine));
        Assert.Equal("/home/me/Games/Snow-Proton/pfx", layout.DefaultPrefix(WineRunner.Proton));
        Assert.Equal("/home/me/Games/Snow-umu", layout.DefaultPrefix(WineRunner.Umu));
        Assert.Equal("/home/me/Games/Snow-Prefixes/bf4", layout.GamePrefix("bf4"));
        Assert.Equal(["/home/me/Games/Snow"], layout.OldPrefixesInUse());
    }

    [LinuxOnlyFact]
    public void An_old_proton_or_umu_prefix_stays_the_default_until_the_new_one_exists()
    {
        var old = Layout("/home/me/Games/Snow-Proton/pfx", "/home/me/Games/Snow-umu");
        Assert.Equal("/home/me/Games/Snow-Proton/pfx", old.DefaultPrefix(WineRunner.Proton));
        Assert.Equal("/home/me/Games/Snow-umu", old.DefaultPrefix(WineRunner.Umu));
        Assert.Equal("/home/me/Games/Snow/Prefixes/wine", old.DefaultPrefix(WineRunner.Wine));
        Assert.Equal("/home/me/Games/Snow", old.GamesDir);

        var both = Layout("/home/me/Games/Snow-umu", "/home/me/Games/Snow/Prefixes/umu");
        Assert.Equal("/home/me/Games/Snow/Prefixes/umu", both.DefaultPrefix(WineRunner.Umu));
        Assert.Equal(["/home/me/Games/Snow-umu"], both.OldPrefixesInUse());
    }

    [LinuxOnlyFact]
    public void An_old_wine_prefix_that_already_has_a_Prefixes_folder_still_gets_no_games_in_its_root()
    {
        var layout = Layout("/home/me/Games/Snow/system.reg", "/home/me/Games/Snow/Prefixes", "/home/me/Games/Snow/Prefixes/wine");

        Assert.Null(layout.GamesDir);
        Assert.Equal("/home/me/Games/Snow/Prefixes/wine", layout.DefaultPrefix(WineRunner.Wine));
    }

    [Fact]
    public void The_new_proton_default_is_not_named_pfx_so_it_gets_the_pfx_link()
    {
        Assert.NotEqual("pfx", Path.GetFileName(Layout().DefaultPrefix(WineRunner.Proton)));
    }

    [LinuxOnlyFact]
    public void Known_prefixes_include_old_default_prefixes_still_in_use()
    {
        var layout = Layout("/home/me/Games/Snow-umu", "/home/me/Games/Snow/Prefixes/umu", "/home/me/Games/Snow-Proton/pfx");

        var known = new WineConfig { Prefix = "/games/ea" }.KnownPrefixes(layout);

        Assert.Contains("/games/ea", known);
        Assert.Contains("/home/me/Games/Snow-umu", known);
        Assert.Contains("/home/me/Games/Snow/Prefixes/umu", known);
        Assert.Contains("/home/me/Games/Snow-Proton/pfx", known);
        Assert.Contains("/home/me/Games/Snow/Prefixes/wine", known);
        Assert.Equal(known.Count, known.Distinct().Count());
    }

    [LinuxOnlyFact]
    public void Without_a_games_folder_setting_games_go_to_the_Snow_games_folder_outside_any_prefix()
    {
        var locator = new InstallLocator(new FakeWine { IsNeeded = true, GamesRoot = "/home/me/Games/Snow" }, new FakeRegistry());

        Assert.Equal("/home/me/Games/Snow/Battlefield 4", locator.DefaultDirectory(Bf4, null));
        Assert.Equal("/data/games/Battlefield 4", locator.DefaultDirectory(Bf4, "/data/games"));
    }

    [LinuxOnlyFact]
    public void A_game_Snow_installed_in_its_games_folder_is_found_without_a_registry_entry()
    {
        var root = Path.Combine(Path.GetTempPath(), "snow-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Path.Combine(root, "Battlefield 4");
            Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, "bf4.exe"), "");
            var locator = new InstallLocator(
                new FakeWine { IsNeeded = true, Prefix = Path.Combine(root, "Prefixes", "wine"), GamesRoot = root }, new FakeRegistry());

            Assert.Null(locator.Locate(Bf4, null));
            Assert.Equal(game, locator.FindCopy(Bf4)?.InstallDir);

            InstalledBuild.Record(game, "build-1", "1.0");
            Assert.Equal(game, locator.Locate(Bf4, null)?.InstallDir);
            Assert.Null(locator.FindCopy(Bf4));
            Assert.Null(locator.OtherPrefixHolding(game));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [LinuxOnlyFact]
    public void A_game_counts_as_set_up_only_where_its_registry_entry_points_at_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "snow-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Path.Combine(root, "Battlefield 4");
            Directory.CreateDirectory(Path.Combine(game, "__Installer"));
            File.WriteAllText(Path.Combine(game, "bf4.exe"), "");
            File.WriteAllText(Path.Combine(game, "__Installer", "installerdata.xml"), "<DiPManifest />");
            InstalledBuild.Record(game, "build-1", "1.0");
            var prefix = Path.Combine(root, "Prefixes", "umu");
            Directory.CreateDirectory(Path.Combine(prefix, "dosdevices"));
            Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "z:"), "/");
            Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "x:"), root);
            var locator = new InstallLocator(new FakeWine { IsNeeded = true, Prefix = prefix, GamesRoot = root }, new FakeRegistry());

            Assert.True(locator.Locate(Bf4, null)?.NeedsSetup);
            Assert.False(InstallLocator.IsRegisteredIn(prefix, Bf4, game));

            File.WriteAllText(Path.Combine(prefix, "system.reg"),
                "WINE REGISTRY Version 2\n\n[Software\\\\EA Games\\\\Battlefield 4] 1\n\"Install Dir\"=\"X:\\\\old\\\\Battlefield 4\\\\\"\n");
            Assert.False(InstallLocator.IsRegisteredIn(prefix, Bf4, game));

            File.WriteAllText(Path.Combine(prefix, "system.reg"),
                "WINE REGISTRY Version 2\n\n[Software\\\\EA Games\\\\Battlefield 4] 1\n\"Install Dir\"=\"Z:" + game.Replace("/", "\\\\") + "\\\\\"\n");
            Assert.True(InstallLocator.IsRegisteredIn(prefix, Bf4, game));
            Assert.False(locator.Locate(Bf4, null)?.NeedsSetup);

            File.WriteAllText(Path.Combine(prefix, "system.reg"),
                "WINE REGISTRY Version 2\n\n[Software\\\\EA Games\\\\Battlefield 4] 1\n\"Install Dir\"=\"X:\\\\Battlefield 4\\\\\"\n");
            Assert.True(InstallLocator.IsRegisteredIn(prefix, Bf4, game));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
