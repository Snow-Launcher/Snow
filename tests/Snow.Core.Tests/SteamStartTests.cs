using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class SteamStartTests
{
    private int _started;
    private int _told;

    private Task<string?> EnsureAsync(string? startProblem, params SteamState[] states)
    {
        var next = new Queue<SteamState>(states);
        return SteamStart.EnsureAsync(() => next.Count > 1 ? next.Dequeue() : next.Peek(), () => { _started++; return startProblem; }, () => _told++,
            TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(5), CancellationToken.None);
    }

    [Fact]
    public async Task A_running_Steam_is_left_alone()
    {
        Assert.Null(await EnsureAsync(null, SteamState.Ready));
        Assert.Equal((0, 0), (_started, _told));
    }

    [Fact]
    public async Task A_closed_Steam_is_started_once_and_waited_for()
    {
        Assert.Null(await EnsureAsync(null, SteamState.Stopped, SteamState.Stopped, SteamState.Starting, SteamState.Ready));
        Assert.Equal((1, 1), (_started, _told));
    }

    [Fact]
    public async Task A_Steam_that_is_just_starting_is_only_waited_for()
    {
        Assert.Null(await EnsureAsync(null, SteamState.Starting, SteamState.Ready));
        Assert.Equal((0, 1), (_started, _told));
    }

    [Fact]
    public async Task Nobody_waits_for_a_Steam_that_wont_come()
    {
        Assert.NotNull(await EnsureAsync(null, SteamState.SignedOut));
        Assert.Equal("gone", await EnsureAsync("gone", SteamState.Stopped));
        Assert.Equal(0, _told);
        Assert.NotNull(await EnsureAsync(null, SteamState.Starting));
    }

    [Theory]
    [InlineData(null, true, SteamState.Stopped)]
    [InlineData(5, false, SteamState.Starting)]
    [InlineData(5, true, SteamState.Ready)]
    [InlineData(300, false, SteamState.SignedOut)]
    public void Steams_state_comes_from_its_process_and_its_user(int? seconds, bool signedIn, SteamState state) =>
        Assert.Equal(state, SteamStart.StateOf(seconds is { } s ? TimeSpan.FromSeconds(s) : null, signedIn));
}
