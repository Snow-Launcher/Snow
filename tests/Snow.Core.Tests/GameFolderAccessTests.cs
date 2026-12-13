using System.Diagnostics;
using System.Runtime.Versioning;
using Snow.App;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.Core.Tests;

[SupportedOSPlatform("windows")]
public class GameFolderAccessTests
{
    private static void Icacls(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("icacls.exe", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [WindowsOnlyFact]
    public void A_folder_only_administrators_may_change_is_found_and_opened_for_the_user()
    {
        var game = Directory.CreateTempSubdirectory("snow locked game ").FullName;
        var pack = Directory.CreateDirectory(Path.Combine(game, "Update", "Xpack2")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(pack, "Data")).FullName;
        var file = Path.Combine(data, "cas.cat");
        File.WriteAllText(file, "old");
        try
        {
            Assert.Null(GameFolderAccess.Locked(game));

            foreach (var path in new[] { file, data, pack }) Icacls($"\"{path}\" /inheritance:r /grant *S-1-5-32-545:RX");
            Assert.Equal(pack, GameFolderAccess.Locked(game));
            Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(file, "new"));

            Assert.Equal(1, GameFolderAccess.GrantHere([game, GameFolderAccess.CurrentUser()]));
            Directory.CreateDirectory(Path.Combine(game, "__Installer"));
            Assert.Equal(1, GameFolderAccess.GrantHere([game, "S-1-1-0"]));
            Assert.Equal(pack, GameFolderAccess.Locked(game));
            Assert.Equal(0, GameFolderAccess.GrantHere([game, GameFolderAccess.CurrentUser()]));
            Assert.Null(GameFolderAccess.Locked(game));
            File.WriteAllText(file, "new");
            Directory.Delete(pack, recursive: true);
            Assert.False(Directory.Exists(pack));
        }
        finally
        {
            Icacls($"\"{game}\" /reset /T /C /Q");
            Directory.Delete(game, recursive: true);
        }
    }

    [WindowsOnlyFact]
    public async Task Saying_no_changes_nothing()
    {
        var game = Directory.CreateTempSubdirectory("snow-locked-game-").FullName;
        Icacls($"\"{game}\" /inheritance:r /grant *S-1-5-32-545:RX");
        try
        {
            var asked = "";
            var access = new GameFolderAccess { Ask = name => { asked = name; return Task.FromResult(false); } };

            Assert.False(await access.EnsureAsync("Battlefield 3", game, NullReporter.Instance));
            Assert.Equal("Battlefield 3", asked);
            Assert.True(GameFolderAccess.NeedsPermission(game));
        }
        finally
        {
            Icacls($"\"{game}\" /reset /T /C /Q");
            Directory.Delete(game, recursive: true);
        }
    }

    [WindowsOnlyFact]
    public async Task Moving_or_downloading_over_a_locked_game_asks_first()
    {
        var root = Directory.CreateTempSubdirectory("snow-locked-game-").FullName;
        var game = Directory.CreateDirectory(Path.Combine(root, "Battlefield 3")).FullName;
        File.WriteAllText(Path.Combine(game, "bf3.exe"), "game");
        var pack = Directory.CreateDirectory(Path.Combine(game, "Update")).FullName;
        Icacls($"\"{pack}\" /inheritance:r /grant *S-1-5-32-545:RX");
        try
        {
            var asked = 0;
            var access = new GameFolderAccess { Ask = _ => { asked++; return Task.FromResult(false); } };
            var wine = new WineEnvironment();
            var profile = new GameProfile("bf3", "Battlefield 3", "bf3.exe", "k", "k2", "v", "1", "pipe", "bf3");
            var target = Path.Combine(root, "moved");

            Assert.False(await new GameMove(wine, MachineRegistry.Create(wine), null!, access)
                .RunAsync(new GameInstall(profile, game, Path.Combine(game, "bf3.exe")), target, NullReporter.Instance));
            Assert.False(await new InstallService(null!, wine, null!, null!, null!, null!, null!, access)
                .InstallGameAsync(profile, game, new DownloadSettings(), NullReporter.Instance));

            Assert.Equal(2, asked);
            Assert.False(Directory.Exists(target));
            Assert.Equal("game", File.ReadAllText(Path.Combine(game, "bf3.exe")));
        }
        finally
        {
            Icacls($"\"{root}\" /reset /T /C /Q");
            Directory.Delete(root, recursive: true);
        }
    }

    [WindowsOnlyFact]
    public async Task A_game_the_user_may_change_needs_no_permission()
    {
        var game = Directory.CreateTempSubdirectory("snow-open-game-").FullName;
        try { Assert.True(await new GameFolderAccess { Ask = _ => throw new InvalidOperationException() }.EnsureAsync("Battlefield 3", game, NullReporter.Instance)); }
        finally { Directory.Delete(game, recursive: true); }
    }
}
