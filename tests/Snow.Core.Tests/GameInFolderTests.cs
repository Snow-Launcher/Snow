using Snow.App;
using Snow.Cli;
using Snow.Core.Game;

namespace Snow.Core.Tests;

public sealed class GameInFolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "snow-in-folder-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly InstallLocator _locator = new(new FakeWine(), new FakeRegistry());

    private static GameProfile Game(string id, string exe, string contentId) => new(id, id, exe, "", "", "", contentId, "", "");

    private static readonly GameProfile Bf3 = Game("bf3", "bf3.exe", "71067");
    private static readonly GameProfile Bf4 = Game("bf4", "bf4.exe", "1007968");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_game_whose_program_is_there_is_found()
    {
        File.WriteAllText(Path.Combine(_dir, "bf4.exe"), "");

        Assert.Equal("bf4", LibraryService.GameIn(_dir, [Bf3, Bf4], _locator)?.Id);
    }

    [Fact]
    public void Of_two_with_the_same_program_the_folders_manifest_decides()
    {
        File.WriteAllText(Path.Combine(_dir, "game.exe"), "");
        GameProfile one = Game("one", "game.exe", "1"), two = Game("two", "game.exe", "2");
        Assert.Null(LibraryService.GameIn(_dir, [one, two], _locator));

        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.WriteAllText(Path.Combine(_dir, "__Installer", "installerdata.xml"),
            @"<DiPManifest version=""4.0""><contentIDs><contentID>2</contentID></contentIDs></DiPManifest>");

        Assert.Equal("two", LibraryService.GameIn(_dir, [one, two], _locator)?.Id);
    }

    [Fact]
    public void Another_folder_holds_no_game() => Assert.Null(LibraryService.GameIn(_dir, [Bf3, Bf4], _locator));

    [Fact]
    public void Only_a_folder_names_no_game_and_nothing_means_bf3()
    {
        Assert.Equal((null, _dir), CliSupport.ParseGameAndDir(["launch", _dir]));
        Assert.Equal(("bf4", _dir), CliSupport.ParseGameAndDir(["launch", "bf4", _dir]));
        Assert.Equal(("bf3", null), CliSupport.ParseGameAndDir(["launch"]));
    }
}
