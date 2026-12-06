using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class GameImageTests
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "Battlefield 3");

    [Fact]
    public void The_game_exe_counts_as_the_game_running() =>
        Assert.True(GameLauncher.IsGameImage(Path.Combine(Dir, "bf3.exe"), Dir));

    [Fact]
    public void EA_helpers_and_the_installer_do_not_count() =>
        Assert.All(new[] { Path.Combine(Dir, "Core", "EACoreServer.exe"), Path.Combine(Dir, "__Installer", "Touchup.exe") },
            path => Assert.False(GameLauncher.IsGameImage(path, Dir)));

    [Fact]
    public void Another_folder_with_the_same_start_does_not_count() =>
        Assert.False(GameLauncher.IsGameImage(Dir + " CTE" + Path.DirectorySeparatorChar + "bf3.exe", Dir));
}
