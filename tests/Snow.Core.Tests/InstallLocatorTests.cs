using Snow.Core.Game;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class InstallLocatorTests
{
    private static readonly GameProfile Bf3 = new(
        Id: "bf3", DisplayName: "Battlefield 3", ExecutableName: "bf3.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 3", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 3",
        RegistryValue: "Install Dir", ContentId: "71067", PipeName: "venice_snowroller",
        ProcessName: "bf3");

    private static readonly InstallLocator Locator = new(new FakeWine(), new FakeRegistry());

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bf3-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Validate_returns_install_when_executable_present()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, Bf3.ExecutableName), "");

            var install = Locator.Validate(Bf3, dir);

            Assert.NotNull(install);
            Assert.Equal(dir, install!.InstallDir);
            Assert.Equal(Path.Combine(dir, Bf3.ExecutableName), install.ExecutablePath);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_skips_a_download_that_did_not_finish()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, Bf3.ExecutableName), "");
            InstalledBuild.Begin(dir, Work.Install);
            Assert.Null(Locator.Validate(Bf3, dir));

            InstalledBuild.Record(dir, "build-1", "1.0");
            Assert.False(Locator.Validate(Bf3, dir)!.UpdateUnfinished);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void An_update_that_did_not_finish_keeps_the_game_but_marks_it()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, Bf3.ExecutableName), "");
            InstalledBuild.Record(dir, "build-1", "1.0");
            InstalledBuild.Begin(dir, Work.Update);

            Assert.True(Locator.Validate(Bf3, dir)!.UpdateUnfinished);
            Assert.Equal("build-1", InstalledBuild.Read(dir).BuildId);
            Assert.False(InstalledBuild.IsComplete(dir));

            InstalledBuild.Finish(dir);
            Assert.False(Locator.Validate(Bf3, dir)!.UpdateUnfinished);
            Assert.Equal("build-1", InstalledBuild.Read(dir).BuildId);
            Assert.True(InstalledBuild.IsComplete(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Recording_the_new_build_ends_the_unfinished_work()
    {
        var dir = NewTempDir();
        try
        {
            InstalledBuild.Begin(dir, Work.Install);
            Assert.Equal(Work.Install, InstalledBuild.Unfinished(dir));
            Assert.Null(InstalledBuild.Read(dir).BuildId);

            InstalledBuild.Record(dir, "build-2", "2.0");
            Assert.Null(InstalledBuild.Unfinished(dir));
            Assert.Equal("build-2", InstalledBuild.Read(dir).BuildId);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"SOFTWARE\EA Games\Mirrors Edge Catalyst", "1026480", false)]
    [InlineData(@"SOFTWARE\EA Games\Battlefield 2042", "another edition", true)]
    [InlineData(@"SOFTWARE\WOW6432Node\EA Games\Battlefield 2042", "another edition", true)]
    [InlineData(@"SOFTWARE\EA Games\Renamed", "193874", true)]
    public void A_check_file_every_game_has_needs_the_manifest_to_name_the_game(string key, string contentId, bool found)
    {
        var bf2042 = Bf3 with
        {
            Id = "bf2042", ExecutableName = @"__Installer\installerdata.xml", ContentId = "193874",
            RegistryKey = @"SOFTWARE\EA Games\Battlefield 2042", RegistryKeyFallback = @"SOFTWARE\EA Games\Battlefield 2042",
            InstallFolder = "Snow Test " + Guid.NewGuid().ToString("N"),
        };
        var dir = NewTempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "__Installer"));
            File.WriteAllText(Path.Combine(dir, "game.exe"), "");
            File.WriteAllText(Path.Combine(dir, "__Installer", "installerdata.xml"),
                $@"<DiPManifest version=""4.0""><contentIDs><contentID>{contentId}</contentID></contentIDs><runtime><launcher><filePath>[HKEY_LOCAL_MACHINE\{key}\Install Dir]game.exe</filePath></launcher></runtime></DiPManifest>");
            var steam = new OtherLauncherGame(OtherLaunchers.Steam, "Some game", [dir], null) { FullyInstalled = true };
            var locator = new InstallLocator(new FakeWine { IsNeeded = true, OtherLauncherGames = [steam] }, new FakeRegistry());

            Assert.Equal(found ? dir : null, locator.Locate(bf2042, null)?.InstallDir);
            Assert.Equal(found, locator.FindCopy(bf2042) is not null || locator.Locate(bf2042, dir) is not null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_returns_null_when_executable_missing()
    {
        var dir = NewTempDir();
        try
        {
            Assert.Null(Locator.Validate(Bf3, dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_returns_null_for_missing_directory()
    {
        Assert.Null(Locator.Validate(Bf3, Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public void Locate_uses_configured_directory_first()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, Bf3.ExecutableName), "");

            Assert.NotNull(Locator.Locate(Bf3, dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Locate_follows_the_registry_in_the_games_own_view_of_the_path()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, Bf3.ExecutableName), "");
            var wine = new FakeWine { IsNeeded = true };
            var registry = new FakeRegistry().With(Bf3.RegistryKey, Bf3.RegistryValue, wine.ToWindowsPath(dir));

            var install = new InstallLocator(wine, registry).LocateRegistered(Bf3);

            Assert.Equal(dir, install?.InstallDir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_registry_entry_for_a_folder_that_is_gone_is_no_install()
    {
        var wine = new FakeWine { IsNeeded = true };
        var registry = new FakeRegistry().With(Bf3.RegistryKey, Bf3.RegistryValue, @"Z:\nowhere\Battlefield 3");

        Assert.Null(new InstallLocator(wine, registry).LocateRegistered(Bf3));
    }

    [Fact]
    public void New_games_go_into_the_games_folder_when_one_is_set()
    {
        var locator = new InstallLocator(new FakeWine { IsNeeded = true }, new FakeRegistry());

        Assert.Equal(Path.Combine("/data/games", "Battlefield 3"), locator.DefaultDirectory(Bf3, "/data/games"));
        Assert.Equal(Path.Combine("/fake/prefix", "drive_c", "Program Files", "EA Games", "Battlefield 3"), locator.DefaultDirectory(Bf3, null));
    }

    [Fact]
    public void Validate_skips_a_game_without_an_executable_name()
    {
        var dir = NewTempDir();
        try
        {
            var unknown = Bf3 with { ExecutableName = null! };

            Assert.Null(Locator.Validate(unknown, dir));
            Assert.Null(Locator.Validate(Bf3 with { ExecutableName = "" }, dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Catalog_entries_without_an_install_check_have_empty_strings()
    {
        var check = InstallCheckOverride.Parse(null);
        Assert.Equal(("", "", ""), (check.RegistryKey, check.RegistryValue, check.ExecutableName));
        Assert.Equal("", InstallCheckOverride.Parse("[no separator]game.exe").ExecutableName);

        var cached = System.Text.Json.JsonSerializer.Deserialize<Snow.Content.Library.GameCatalogEntry>("""{"OfferId":"Origin.OFR.50.0002694","MasterTitleId":7}""");
        var entry = Snow.Content.Library.GameCatalogCache.Complete(cached)!;
        Assert.Equal("", entry.ExecutableName);
        Assert.Equal("", entry.RegistryKey);
        Assert.Equal("", entry.InstallationDirectory);
        Assert.Equal(7, entry.MasterTitleId);
    }
}
