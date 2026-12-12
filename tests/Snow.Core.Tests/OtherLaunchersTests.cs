using Snow.Core.Game;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class OtherLaunchersTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OtherLaunchers", name));

    [Fact]
    public void Heroic_sideloaded_games_give_their_folder_or_the_executable_folder()
    {
        var games = OtherLaunchers.ParseHeroicSideload(Fixture("heroic-sideload-library.json"));

        Assert.Equal(
            [
                new OtherLaunchers.HeroicEntry("kQ3xbf4", "Battlefield 4", "/home/user/Games/Heroic/Battlefield 4"),
                new OtherLaunchers.HeroicEntry("p9Zbf3", "Battlefield 3", "/home/user/Games/BF3"),
            ],
            games);
    }

    [Fact]
    public void Legendary_games_are_read_without_their_dlcs()
    {
        var games = OtherLaunchers.ParseLegendaryInstalled(Fixture("legendary-installed.json"));

        Assert.Equal([new OtherLaunchers.HeroicEntry("Fennec", "Battlefield 2042", "/home/user/Games/Heroic/Battlefield 2042")], games);
    }

    [Fact]
    public void Gog_games_are_read_with_their_install_path()
    {
        var games = OtherLaunchers.ParseGogInstalled(Fixture("gog-installed.json"));

        Assert.Equal([new OtherLaunchers.HeroicEntry("1207658934", "1207658934", "/home/user/Games/Heroic/Dungeon Keeper")], games);
    }

    [Fact]
    public void The_heroic_prefix_comes_from_the_game_settings()
    {
        var json = Fixture("heroic-gamesconfig.json");

        Assert.Equal("/home/user/Games/Heroic/Prefixes/default/Battlefield 4", OtherLaunchers.ParseHeroicPrefix(json, "kQ3xbf4"));
        Assert.Null(OtherLaunchers.ParseHeroicPrefix(json, "other"));
        Assert.Null(OtherLaunchers.ParseHeroicPrefix("not json", "kQ3xbf4"));
    }

    [Fact]
    public void A_lutris_game_gives_its_working_folder_the_exe_folder_and_the_prefix()
    {
        var game = OtherLaunchers.ParseLutrisGame(Fixture("lutris-bf4.yml"), "battlefield-4");

        Assert.NotNull(game);
        Assert.Equal(OtherLaunchers.Lutris, game!.Launcher);
        Assert.Equal(["/home/user/Games/Battlefield 4"], game.Folders);
        Assert.Equal("/home/user/Games/bf4-prefix", game.Prefix);
    }

    [Fact]
    public void A_relative_lutris_exe_is_inside_the_prefix()
    {
        var game = OtherLaunchers.ParseLutrisGame(Fixture("lutris-ea-app.yml"), "ea-app");

        Assert.Equal(["/home/user/Games/ea-app/drive_c/Program Files/Electronic Arts/EA Desktop/EA Desktop"], game!.Folders);
        Assert.Equal("/home/user/Games/ea-app", game.Prefix);
    }

    [Fact]
    public void A_lutris_file_without_a_game_section_is_skipped() =>
        Assert.Null(OtherLaunchers.ParseLutrisGame("wine:\n  version: x\nsystem: {}\n", "empty"));

    [Fact]
    public void Find_reads_heroic_flatpak_and_lutris_files_under_home()
    {
        var home = Path.Combine(Path.GetTempPath(), "snow-home-" + Guid.NewGuid().ToString("N"));
        try
        {
            var heroic = Path.Combine(home, ".var", "app", "com.heroicgameslauncher.hgl", "config", "heroic");
            Write(Path.Combine(heroic, "sideload_apps", "library.json"), Fixture("heroic-sideload-library.json"));
            Write(Path.Combine(heroic, "GamesConfig", "kQ3xbf4.json"), Fixture("heroic-gamesconfig.json"));
            Write(Path.Combine(home, ".local", "share", "lutris", "games", "battlefield-4-1700000000.yml"), Fixture("lutris-bf4.yml"));
            Write(Path.Combine(home, ".config", "heroic", "legendaryConfig", "legendary", "installed.json"), "{ broken");

            var games = OtherLaunchers.Find(home);

            Assert.Equal(3, games.Count);
            var bf4 = games.Single(g => g.Title == "Battlefield 4");
            Assert.Equal(OtherLaunchers.Heroic, bf4.Launcher);
            Assert.Equal("/home/user/Games/Heroic/Prefixes/default/Battlefield 4", bf4.Prefix);
            Assert.Null(games.Single(g => g.Title == "Battlefield 3").Prefix);
            Assert.Equal("battlefield-4-1700000000", games.Single(g => g.Launcher == OtherLaunchers.Lutris).Title);
        }
        finally
        {
            if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void A_game_another_launcher_installed_is_offered_as_a_copy_not_counted_as_installed()
    {
        var folder = Path.Combine(Path.GetTempPath(), "snow-other-" + Guid.NewGuid().ToString("N"));
        var profile = new GameProfile("bf3", "Battlefield 3", "bf3.exe", @"SOFTWARE\EA Games\Battlefield 3", @"SOFTWARE\EA Games\Battlefield 3",
            "Install Dir", "71067", "venice_snowroller", "bf3") { InstallFolder = "Snow Test " + Guid.NewGuid().ToString("N") };
        try
        {
            Write(Path.Combine(folder, "bf3.exe"), "");
            var heroic = new OtherLauncherGame(OtherLaunchers.Heroic, "Battlefield 3", [folder], "/home/user/Games/Heroic/Prefixes/default/Battlefield 3");
            var locator = new InstallLocator(new FakeWine { IsNeeded = true, OtherLauncherGames = [heroic] }, new FakeRegistry());

            Assert.Null(locator.Locate(profile, null));
            Assert.Equal(folder, locator.FindCopy(profile)?.InstallDir);
            Assert.Equal(heroic, locator.OtherLauncherHolding(folder));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_game_steam_fully_installed_counts_as_installed_and_needs_setup()
    {
        var home = Path.Combine(Path.GetTempPath(), "snow-steam-" + Guid.NewGuid().ToString("N"));
        var library = Path.Combine(home, "mnt", "SteamLibrary");
        var apps = Path.Combine(library, "steamapps");
        static string Manifest(int id, string name, string dir, int state) =>
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{state}\"\n\t\"installdir\"\t\t\"{dir}\"\n}}\n";
        var profile = new GameProfile("bfh", "Battlefield Hardline", "bfh.exe", @"SOFTWARE\EA Games\Battlefield Hardline", @"SOFTWARE\EA Games\Battlefield Hardline",
            "Install Dir", "1", "", "bfh") { InstallFolder = "Snow Test " + Guid.NewGuid().ToString("N") };
        try
        {
            Write(Path.Combine(home, ".local", "share", "Steam", "steamapps", "libraryfolders.vdf"),
                $"\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{library}\"\n\t}}\n}}\n");
            Write(Path.Combine(apps, "appmanifest_1238880.acf"), Manifest(1238880, "Battlefield™ Hardline", "BFH", 4));
            Write(Path.Combine(apps, "appmanifest_1238860.acf"), Manifest(1238860, "Battlefield 4™", "Battlefield 4", 1026));
            Write(Path.Combine(apps, "appmanifest_5.acf"), Manifest(5, "Beltmatic", "Beltmatic", 4));
            Write(Path.Combine(apps, "common", "BFH", "bfh.exe"), "");
            Write(Path.Combine(apps, "common", "BFH", "__Installer", "installerdata.xml"), "<x/>");
            Write(Path.Combine(apps, "common", "Battlefield 4", "__Installer", "installerdata.xml"), "<x/>");
            Write(Path.Combine(apps, "common", "Beltmatic", "Beltmatic.exe"), "");

            var game = Assert.Single(OtherLaunchers.Find(home));
            var found = new InstallLocator(new FakeWine { IsNeeded = true, OtherLauncherGames = [game] }, new FakeRegistry()).Locate(profile, null);

            Assert.Equal((OtherLaunchers.Steam, "Battlefield™ Hardline", null), (game.Launcher, game.Title, game.Prefix));
            Assert.Equal(Path.Combine(apps, "common", "BFH"), found?.InstallDir);
            Assert.True(found!.NeedsSetup);
        }
        finally
        {
            if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void Other_launchers_are_not_looked_at_without_wine()
    {
        var folder = Path.Combine(Path.GetTempPath(), "snow-other-" + Guid.NewGuid().ToString("N"));
        var heroic = new OtherLauncherGame(OtherLaunchers.Heroic, "Battlefield 3", [folder], null);
        var locator = new InstallLocator(new FakeWine { IsNeeded = false, OtherLauncherGames = [heroic] }, new FakeRegistry());

        Assert.Null(locator.OtherLauncherHolding(folder));
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
