using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class GameFilesTests
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly GameProfile Bf3 = new(
        Id: "bf3", DisplayName: "Battlefield 3", ExecutableName: "bf3.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 3", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 3",
        RegistryValue: "Install Dir", ContentId: "71067", PipeName: "venice_snowroller",
        ProcessName: "bf3");

    private static readonly FakeWine Wine = new() { IsNeeded = true };

    private static (string Root, GameInstall Install) NewGame()
    {
        var root = Path.Combine(Path.GetTempPath(), "snow-tests", Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(root, "old", "Battlefield 3");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "bf3.exe"), "exe");
        return (root, new GameInstall(Bf3, dir, Path.Combine(dir, "bf3.exe")));
    }

    [Fact]
    public void ThePlanFindsTheGamesUninstallEntryByItsFolder()
    {
        var (root, install) = NewGame();
        try
        {
            var registry = new FakeRegistry()
                .With(UninstallKey + @"\{BF3}", "InstallLocation", Wine.ToWindowsPath(install.InstallDir) + "\\")
                .With(UninstallKey + @"\{BF3}", "UninstallString", "\"C:\\Program Files\\EAInstaller\\Cleanup.exe\" uninstall_game")
                .With(UninstallKey + @"\{Other}", "InstallLocation", @"Z:\elsewhere");

            var plan = new GameUninstall(Wine, registry, TempSettings.Create()).Plan(install);

            Assert.Equal("\"C:\\Program Files\\EAInstaller\\Cleanup.exe\" uninstall_game", plan.Uninstaller);
            Assert.Contains(UninstallKey + @"\{BF3}", plan.RegistryKeys);
            Assert.DoesNotContain(UninstallKey + @"\{Other}", plan.RegistryKeys);
            Assert.Contains(Bf3.RegistryKey, plan.RegistryKeys);
            Assert.Equal(3, plan.Bytes);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task AMovedGameIsFoundAtItsNewFolder()
    {
        var (root, install) = NewGame();
        try
        {
            var oldPath = Wine.ToWindowsPath(install.InstallDir);
            var registry = new FakeRegistry()
                .With(Bf3.RegistryKey, Bf3.RegistryValue, oldPath)
                .With(Bf3.RegistryKey + @"\DLC", "Path", oldPath + @"\Update\Xpack0")
                .With(Bf3.RegistryKey, "Other", oldPath + " Premium");
            var to = Path.Combine(root, "new", "Battlefield 3");

            var moved = await new GameMove(Wine, registry, new GameUninstall(Wine, registry, TempSettings.Create()), new GameFolderAccess()).RunAsync(install, to, new NullReporter());

            Assert.True(moved);
            Assert.True(File.Exists(Path.Combine(to, "bf3.exe")));
            Assert.False(Directory.Exists(install.InstallDir));
            var newPath = Wine.ToWindowsPath(to);
            Assert.Equal(newPath, registry.Keys[Bf3.RegistryKey][Bf3.RegistryValue]);
            Assert.Equal(newPath + @"\Update\Xpack0", registry.Keys[Bf3.RegistryKey + @"\DLC"]["Path"]);
            Assert.Equal(oldPath + " Premium", registry.Keys[Bf3.RegistryKey]["Other"]);
            Assert.Equal(to, new InstallLocator(Wine, registry).LocateRegistered(Bf3)?.InstallDir);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task AGameIsNotMovedIntoItsOwnFolder()
    {
        var (root, install) = NewGame();
        try
        {
            var registry = new FakeRegistry();
            var moved = await new GameMove(Wine, registry, new GameUninstall(Wine, registry, TempSettings.Create()), new GameFolderAccess())
                .RunAsync(install, Path.Combine(install.InstallDir, "inside"), new NullReporter());

            Assert.False(moved);
            Assert.True(File.Exists(install.ExecutablePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class NullReporter : IReporter
    {
        public void Info(string message) { }
        public void Warn(string message) { }
    }
}
