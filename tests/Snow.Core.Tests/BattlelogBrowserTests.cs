using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class BattlelogBrowserTests
{
    [Fact]
    public void Firefox_prefs_report_windows_everywhere_battlelog_can_look()
    {
        var prefs = BattlelogBrowser.FirefoxPrefs();

        Assert.Contains("user_pref(\"general.useragent.override\", \"Mozilla/5.0 (Windows NT 10.0;", prefs);
        Assert.Contains("user_pref(\"general.platform.override\", \"Win32\");", prefs);
        Assert.Contains("user_pref(\"general.oscpu.override\", \"Windows NT 10.0; Win64; x64\");", prefs);
        Assert.Contains("user_pref(\"general.appversion.override\", \"5.0 (Windows)\");", prefs);
        Assert.DoesNotContain("Linux", prefs);
    }

    [Theory]
    [InlineData("https://battlelog.battlefield.com/bf4/servers/show/pc/abc/?x=1", "bf4", "/bf4/servers/show/pc/abc/?x=1")]
    [InlineData("https://battlelog.battlefield.com/bf3/user/Someone/", "bf3", "/bf3/user/Someone/")]
    [InlineData("https://battlelog.battlefield.com/bfh/", "bfh", "/bfh/")]
    public void BattlelogPagesSignInAndReturn(string url, string section, string path) =>
        Assert.Equal((section, path), BattlelogBrowser.SignInTarget(url));

    [Theory]
    [InlineData("Exec=/home/user/AppImages/Helium-0.23.AppImage %U", "/home/user/AppImages/Helium-0.23.AppImage")]
    [InlineData("Exec=\"/opt/My Apps/helium\" %U", "/opt/My Apps/helium")]
    [InlineData("Exec=helium-browser", "helium-browser")]
    [InlineData("Exec=/usr/bin/flatpak run --command=chromium org.chromium.Chromium", null)]
    [InlineData("Exec=falkon %u", null)]
    [InlineData("Name=Nothing", null)]
    public void The_default_browser_is_used_when_it_is_a_chromium(string line, string? program) =>
        Assert.Equal(program, BattlelogBrowser.ChromiumProgram("[Desktop Entry]\n" + line + "\n"));

    [Theory]
    [InlineData("https://battlelog.battlefield.com/")]
    [InlineData("https://example.com/bf4/servers/")]
    [InlineData("not a url")]
    public void OtherPagesOpenAsTheyAre(string url) => Assert.Null(BattlelogBrowser.SignInTarget(url));

    [Fact]
    public void SignInUrlCarriesTheReturnPage()
    {
        Assert.Equal("https://battlelog.battlefield.com/bf4/sso/?tokentype=code&returnUrl=%2Fbf4%2Fservers%2F%3Fx%3D1&code=c%2B1",
            BattlelogSession.BrowserSignInUrl("bf4", "c+1", "/bf4/servers/?x=1"));
        Assert.Equal("https://battlelog.battlefield.com/bf4/sso/?tokentype=code&code=c",
            BattlelogSession.BrowserSignInUrl("bf4", "c", "//evil.example/"));
    }
}
