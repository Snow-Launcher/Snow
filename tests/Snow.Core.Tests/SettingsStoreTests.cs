using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class SettingsStoreTests
{
    [Fact]
    public void NoFileMeansTheDefaults() => Assert.Equal(new SnowSettings().Language, TempSettings.Create().Load().Language);

    [Fact]
    public void AChangeFromAnotherSnowCountsFromTheNextRead()
    {
        var one = TempSettings.Create();
        ISettingsStore other = new SettingsStore(one.FilePath);
        var first = one.Load();

        other.Update(s => s with { Discord = !first.Discord });

        Assert.Equal(!first.Discord, one.Load().Discord);
    }

    [Fact]
    public void LaunchProfilesAreKeptInTheSettings()
    {
        var settings = TempSettings.Create();
        var profiles = new LaunchProfiles(settings);

        profiles.Save("bf4", new LaunchProfile("mango", "", new() { ["MANGOHUD"] = "1" }));
        profiles.SetDefault("bf4", "mango");

        Assert.Equal("mango", new LaunchProfiles(new SettingsStore(settings.FilePath)).Pick("bf4", null, out _)?.Name);
        Assert.True(profiles.Remove("bf4", "mango"));
        Assert.Null(profiles.DefaultName("bf4"));
    }

    [Fact]
    public void ANotificationKindCanBeOffOnItsOwn()
    {
        var notifications = new Notifications(TempSettings.Create());

        notifications.Set(NotificationKind.Friends, on: false);

        Assert.False(notifications.Enabled(NotificationKind.Friends));
        Assert.Equal(new SnowSettings().Notifications, notifications.Enabled(NotificationKind.Updates));
    }

    [Fact]
    public void ADamagedFileIsKeptBeforeAnythingIsSavedOverIt()
    {
        var store = TempSettings.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        const string torn = "{\n  \"language\": \"de_DE\",\n  \"launchProf";
        File.WriteAllText(store.FilePath, torn);

        Assert.Null(store.Load().Language);
        store.Update(s => s with { Gravatar = true });

        Assert.Equal(torn, File.ReadAllText(store.DamagedCopyPath));
        Assert.True(store.Load().Gravatar);
    }

    [Fact]
    public void AnEmptyFileMeansTheDefaultsAndKeepsNoCopy()
    {
        var store = TempSettings.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "");

        store.Update(s => s with { Gravatar = true });

        Assert.True(store.Load().Gravatar);
        Assert.False(File.Exists(store.DamagedCopyPath));
    }

    [Fact]
    public void AChangeIsRefusedWhileTheFileCannotBeRead()
    {
        var store = TempSettings.Create();
        store.Save(new SnowSettings { Language = "de_DE" });
        var before = File.ReadAllBytes(store.FilePath);

        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => store.Update(s => s with { Gravatar = true }));

        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
    }

    [Fact]
    public async Task AReadDuringASaveSeesTheWholeFile()
    {
        var store = TempSettings.Create();
        var languages = Enumerable.Range(0, 5000).ToDictionary(i => "game" + i.ToString(CultureInfo.InvariantCulture), _ => "de_DE");
        var settings = new SnowSettings { DownloadLimit = 42, GameLanguages = languages };
        store.Save(settings);
        var reader = new SettingsStore(store.FilePath);
        var torn = 0;

        var writing = Task.Run(() => { for (var i = 0; i < 100; i++) store.Save(settings); });
        while (!writing.IsCompleted)
        {
            var read = reader.Load();
            if (read.DownloadLimit != 42 || read.GameLanguages.Count != languages.Count) torn++;
        }
        await writing;

        Assert.Equal(0, torn);
        Assert.Equal(["settings.json", "settings.json.lock"], Directory.GetFiles(Path.GetDirectoryName(store.FilePath)!).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ChangesFromTwoStoresAtOnceAreAllKept()
    {
        var one = TempSettings.Create();
        var other = new SettingsStore(one.FilePath);

        Parallel.For(0, 100, i => (i % 2 == 0 ? (ISettingsStore)one : other).Update(s => s with { DownloadLimit = s.DownloadLimit + 1 }));

        Assert.Equal(100, one.Load().DownloadLimit);
    }
}
