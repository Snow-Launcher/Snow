using Snow.Content.Social;
using Xunit;

namespace Snow.Core.Tests;

public class GameAvatarTests
{
    [Fact]
    public void FlatPicturesShowNobodyOnlyWhenTheAppCanTell()
    {
        var cache = new AvatarCache(_ => Task.FromResult<Snow.Content.Library.SalGraphQlClient?>(null), Path.GetTempPath(),
            showsSomeone: bytes => bytes[0] != 0);
        Assert.False(cache.ShowsSomeone([0, 1, 2]));
        Assert.True(cache.ShowsSomeone([7, 1, 2]));

        var hashOnly = new AvatarCache(_ => Task.FromResult<Snow.Content.Library.SalGraphQlClient?>(null), Path.GetTempPath());
        Assert.True(hashOnly.ShowsSomeone([0, 1, 2]));
    }
}

public class PresenceLanguageTests
{
    [Fact]
    public void SnowsLanguageSettingWinsOverWindows()
    {
        Assert.Equal("en-US", Snow.Content.Social.Presence.PresenceMessages.Locale("en_US"));
        Assert.Equal(System.Globalization.CultureInfo.CurrentUICulture.Name is { Length: > 0 } n ? n : null,
            Snow.Content.Social.Presence.PresenceMessages.Locale(null));
    }
}

public class AppInstallTests
{
    [Fact]
    public void ADevelopmentBuildNeverInstallsItself()
    {
        var dir = Directory.CreateTempSubdirectory("snow-dev-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "snow-app.dll"), "");
            Assert.False(Snow.App.AppInstall.Needed(Path.Combine(dir, "snow-app.exe")));
            Assert.False(Snow.App.AppInstall.Needed(null));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
