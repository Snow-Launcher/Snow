using System.Diagnostics;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class EaClientStandInTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe")]
    public void AnotherClientNeedsNoStandIn(string? clientPath) => Assert.False(EaClientStandIn.StandsIn(clientPath));

    [Fact]
    public void SnowsOwnEntryDoes() => Assert.True(EaClientStandIn.StandsIn(EaClientStandIn.Program.ToUpperInvariant()));

    [Fact]
    public async Task ItRunsUntilTheLastGameEnds()
    {
        if (!OperatingSystem.IsWindows()) return;
        bool first = true, second = true;
        var poll = TimeSpan.FromMilliseconds(20);
        Assert.Null(EaClientStandIn.KeepRunning(() => first, TimeSpan.Zero, poll, out var firstEnded));
        var id = Assert.NotNull(EaClientStandIn.RunningId);
        Assert.Null(EaClientStandIn.KeepRunning(() => second, TimeSpan.Zero, poll, out var secondEnded));
        Assert.Equal(id, EaClientStandIn.RunningId);
        first = false;
        await firstEnded;
        Assert.Equal(id, EaClientStandIn.RunningId);
        second = false;
        await secondEnded;
        Assert.Null(EaClientStandIn.RunningId);
        Assert.DoesNotContain(Process.GetProcessesByName("sdiagnhost"), p => p.Id == id && !p.HasExited);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheOnesAGameStartedAreClosedAfterIt(bool byTheGame)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var process = Assert.IsType<Process>(Process.Start(new ProcessStartInfo(EaClientStandIn.Program) { UseShellExecute = false, CreateNoWindow = true }));
        try
        {
            var left = new LeftStandIns("game");
            left.Note(parent => byTheGame && parent == Environment.ProcessId);
            Assert.Equal(byTheGame ? 1 : 0, left.Close());
            Assert.Equal(byTheGame, process.WaitForExit(byTheGame ? 5000 : 200));
            Assert.Equal(0, left.Close());
        }
        finally { if (!process.HasExited) process.Kill(); }
    }
}
