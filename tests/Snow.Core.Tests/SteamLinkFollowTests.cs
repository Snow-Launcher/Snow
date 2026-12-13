using Snow.Cli;
using Xunit;

namespace Snow.Core.Tests;

public sealed class SteamLinkFollowTests
{
    [Theory]
    [InlineData(false, 10, null, false)]
    [InlineData(false, 60, null, true)]
    [InlineData(false, 41, 40, false)]
    [InlineData(false, 44, 40, true)]
    [InlineData(true, 44, 20, false)]
    [InlineData(true, 60, 20, true)]
    public void The_link_handler_leaves_soon_after_the_game(bool antiCheat, int sinceStart, int? lastRunning, bool ended) =>
        Assert.Equal(ended, LaunchCommands.GameEnded(antiCheat, TimeSpan.FromSeconds(sinceStart), lastRunning is { } s ? TimeSpan.FromSeconds(s) : null));
}
