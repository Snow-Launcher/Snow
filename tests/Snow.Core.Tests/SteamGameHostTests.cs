using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class SteamGameHostTests
{
    private static Task<SteamGameHost.Outcome> Listen(string output, Action? stop = null) =>
        SteamGameHost.ListenAsync(new StringReader(output), TimeSpan.FromSeconds(30), stop ?? (() => { }));

    [Fact]
    public async Task A_started_game_is_not_started_again()
    {
        var outcome = await Listen("note Steam won't show the game as running: Steam isn't running.\nstarting\nstarted\n");

        Assert.True(outcome.GameStarted);
        Assert.Equal(["Steam won't show the game as running: Steam isn't running."], outcome.Notes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("note Steam shows the game as running (app 1238820).\n")]
    [InlineData("starting\nfailed Access is denied.\n")]
    public async Task Snow_starts_the_game_itself_when_the_helper_did_not(string output)
    {
        var outcome = await Listen(output);

        Assert.False(outcome.GameStarted);
        Assert.NotEmpty(outcome.Notes);
    }

    [Fact]
    public async Task A_helper_that_ends_while_starting_never_leads_to_a_second_start() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Listen("starting\n"));

    [Fact]
    public async Task A_helper_that_hangs_is_stopped()
    {
        using var output = new HangingReader();

        var outcome = await SteamGameHost.ListenAsync(output, TimeSpan.FromMilliseconds(50), output.End);

        Assert.False(outcome.GameStarted);
    }

    private sealed class HangingReader : StringReader
    {
        private readonly TaskCompletionSource<string?> _line = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HangingReader() : base("") { }

        public void End() => _line.TrySetResult(null);

        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => new(_line.Task);
    }
}
