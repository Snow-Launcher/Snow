using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class HelperOutputTests
{
    [Theory]
    [InlineData("snow-state-pipe-relay: can't reach Snow on port 1")]
    [InlineData("usage: snow-discord-bridge.exe <port> <key>")]
    public void TheHelpersOwnLinesArePassedOn(string line) => Assert.True(HelperOutput.IsOwn(line));

    [Theory]
    [InlineData("INFO: umu-launcher version 1.4.4")]
    [InlineData("ProtonFixes[1] WARN: Skipping fix execution.")]
    [InlineData("Proton: Executable is a unix path, launching with 'umu.exe'.")]
    [InlineData("fsync: up and running.")]
    [InlineData("warn:  OpenXR: Unable to get required Vulkan instance extensions size")]
    [InlineData("")]
    [InlineData(null)]
    public void ProtonsChatterIsNot(string? line) => Assert.False(HelperOutput.IsOwn(line));
}
