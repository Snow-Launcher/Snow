using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class InstallCheckOverrideTests
{
    [Theory]
    [InlineData(@"[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 3\Install Dir]\bf3.exe",
                @"SOFTWARE\EA Games\Battlefield 3", "Install Dir", "bf3.exe")]
    [InlineData(@"[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 4\Install Dir]bf4.exe",
                @"SOFTWARE\EA Games\Battlefield 4", "Install Dir", "bf4.exe")]
    [InlineData(@"[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\BFH\Install Dir]bfh.exe",
                @"SOFTWARE\EA Games\BFH", "Install Dir", "bfh.exe")]
    public void Parses_registry_key_value_and_exe(string raw, string key, string value, string exe)
    {
        var r = InstallCheckOverride.Parse(raw);
        Assert.True(r.IsValid);
        Assert.Equal(key, r.RegistryKey);
        Assert.Equal(value, r.RegistryValue);
        Assert.Equal(exe, r.ExecutableName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("no brackets here")]
    [InlineData("[]bf3.exe")]
    [InlineData(@"[HKLM\OnlyOneSegment]bf3.exe")]
    public void Returns_invalid_for_unexpected_input(string? raw)
    {
        Assert.False(InstallCheckOverride.Parse(raw).IsValid);
    }
}

public class TouchupStepTests
{
    [Theory]
    [InlineData("04:47:04  Installing x86 VC runtime: 14.0.23026.0", "Installing x86 VC runtime: 14.0.23026.0")]
    [InlineData("18:26:01  Started Custom Component Install Phase for: EAAntiCheat.Installer.Tool.exe", "Started Custom Component Install Phase for: EAAntiCheat.Installer.Tool.exe")]
    [InlineData("18:26:06  Successfully installed EAAntiCheat.Installer.Tool.exe.", "Successfully installed EAAntiCheat.Installer.Tool.exe.")]
    [InlineData("18:26:06  Installer finished with exit code: 0", "Installer finished with exit code: 0")]
    [InlineData("04:47:04  Data reader initialized.", null)]
    [InlineData("    Working directory: C:\\Program Files\\EA Games\\Battlefield 2042\\", null)]
    public void Step_PicksTheProgressLines(string line, string? step) =>
        Assert.Equal(step, Snow.Content.Install.GameTouchup.Step(line));
}
