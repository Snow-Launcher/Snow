using Snow.Cli;

namespace Snow.Core.Tests;

public class SnowSetupTests
{
    private const string Installed = @"C:\Users\me\AppData\Local\Programs\Snow\snow.exe";

    [Fact]
    public void LinksGoToTheInstalledCopyOnceItExists() =>
        Assert.Equal(Installed, SnowSetupCommands.HandlerExe(@"C:\Users\me\Downloads\snow.exe", Installed, installedExists: true));

    [Fact]
    public void WithoutAnInstalledCopyLinksGoToTheRunningOne() =>
        Assert.Equal(@"C:\build\snow.exe", SnowSetupCommands.HandlerExe(@"C:\build\snow.exe", Installed, installedExists: false));

    [Theory]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe")]
    [InlineData("/usr/bin/dotnet")]
    [InlineData(null)]
    public void DotnetIsNeverALinkHandler(string? process) =>
        Assert.Null(SnowSetupCommands.HandlerExe(process, Installed, installedExists: false));
}
