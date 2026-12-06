using Snow.Core.Game;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class RunnerSwitchTests
{
    private static readonly GameProfile Bf4 = new(
        Id: "bf4", DisplayName: "Battlefield 4", ExecutableName: "bf4.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 4", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 4",
        RegistryValue: "Install Dir", ContentId: "76889", PipeName: "", ProcessName: "bf4");

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "snow-runner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [LinuxOnlyFact]
    public void A_proton_prefix_not_named_pfx_gets_a_pfx_link_to_itself()
    {
        var dir = NewTempDir();
        try
        {
            var prefix = Path.Combine(dir, "bf4");
            Wine.LinkProtonPrefix(prefix);

            var link = new DirectoryInfo(Path.Combine(prefix, "pfx"));
            Assert.Equal(".", link.LinkTarget);
            Assert.Equal(Path.GetFullPath(prefix), Path.TrimEndingDirectorySeparator(link.ResolveLinkTarget(true)!.FullName));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [LinuxOnlyFact]
    public void A_pfx_prefix_or_an_existing_pfx_folder_is_left_alone()
    {
        var dir = NewTempDir();
        try
        {
            var proton = Path.Combine(dir, "Snow-Proton", "pfx");
            Wine.LinkProtonPrefix(proton);
            Assert.False(Directory.Exists(proton));

            var compat = Path.Combine(dir, "compat");
            Directory.CreateDirectory(Path.Combine(compat, "pfx"));
            Wine.LinkProtonPrefix(compat);
            Assert.Null(new DirectoryInfo(Path.Combine(compat, "pfx")).LinkTarget);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [LinuxOnlyFact]
    public void Known_prefixes_are_the_general_one_each_runners_default_and_each_games_own()
    {
        var config = new WineConfig
        {
            Runner = WineRunner.Wine, Prefix = "/games/ea",
            Games = new()
            {
                ["bf2042"] = new WineGameOverride(Runner: WineRunner.Umu, Prefix: "/games/umu"),
                ["bf4"] = new WineGameOverride(Runner: WineRunner.Wine),
            },
        };

        var known = config.KnownPrefixes();

        Assert.Contains("/games/ea", known);
        Assert.Contains("/games/umu", known);
        foreach (var runner in Enum.GetValues<WineRunner>()) Assert.Contains(WineConfig.DefaultPrefix(runner), known);
        Assert.Equal(known.Count, known.Distinct().Count());
    }

    [LinuxOnlyFact]
    public void A_game_left_in_the_old_prefix_is_still_found_after_switching_runner()
    {
        var dir = NewTempDir();
        try
        {
            var oldPrefix = Path.Combine(dir, "ea");
            var newPrefix = Path.Combine(dir, "Snow-umu");
            var game = Path.Combine(oldPrefix, "drive_c", "Program Files", "EA Games", "Battlefield 4");
            Directory.CreateDirectory(game);
            Directory.CreateDirectory(Path.Combine(newPrefix, "drive_c"));
            File.WriteAllText(Path.Combine(game, "bf4.exe"), "");
            InstalledBuild.Record(game, "build-1", null);
            var locator = new InstallLocator(new FakeWine { IsNeeded = true, Prefix = newPrefix, OtherPrefixes = [oldPrefix] }, new FakeRegistry());

            var install = locator.Locate(Bf4, null);

            Assert.NotNull(install);
            Assert.Equal(game, install!.InstallDir);
            Assert.Equal(oldPrefix, locator.OtherPrefixHolding(install.InstallDir));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_game_in_the_current_prefix_or_outside_any_prefix_is_not_elsewhere()
    {
        var locator = new InstallLocator(new FakeWine { IsNeeded = true, Prefix = "/games/umu", OtherPrefixes = ["/games/ea", "/games/umu-old"] }, new FakeRegistry());

        Assert.Null(locator.OtherPrefixHolding("/games/umu/drive_c/Program Files/EA Games/Battlefield 4"));
        Assert.Null(locator.OtherPrefixHolding("/home/me/Games/Battlefield 4"));
        Assert.Null(locator.OtherPrefixHolding("/games/ea-2/drive_c/Battlefield 4"));
        Assert.Equal("/games/umu-old", locator.OtherPrefixHolding("/games/umu-old/drive_c/Battlefield 4"));
    }
}
