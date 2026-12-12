using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class GameTrackerTests
{
    private static GameProfile Game(string id) => new(id, $"Battlefield {id}", "x.exe", "k", "k2", "v", "1", "pipe", "proc");

    [Fact]
    public async Task A_folder_followed_under_two_game_ids_ends_both_sessions()
    {
        var play = new PlayState();
        var ended = new TaskCompletionSource();
        var tracker = new GameTracker(play, (_, _) => { ended.TrySetResult(); return Task.CompletedTask; }, CancellationToken.None,
            TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(10));
        var running = true;

        tracker.Track(Game("bf4"), @"D:\SteamLibrary\steamapps\common\Battlefield 4", () => running);
        tracker.Track(Game("battlefield-4"), @"D:\SteamLibrary\steamapps\common\Battlefield 4\", () => running, foundRunning: true);
        Assert.Equal(2, play.Sessions.Count);
        Assert.True(tracker.IsTracking(@"d:\steamlibrary\steamapps\common\battlefield 4"));

        running = false;
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(play.Sessions);
        Assert.False(tracker.IsTracking(@"D:\SteamLibrary\steamapps\common\Battlefield 4"));
    }

    [Fact]
    public async Task It_stays_busy_until_the_work_after_the_game_is_done()
    {
        var play = new PlayState();
        var upload = new TaskCompletionSource();
        var uploading = new TaskCompletionSource();
        var tracker = new GameTracker(play, (_, _) => { uploading.TrySetResult(); return upload.Task; }, CancellationToken.None,
            TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));
        Assert.False(tracker.Busy);

        tracker.Track(Game("bf3"), "game", () => false);
        await uploading.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(play.Sessions);
        Assert.True(tracker.Busy);

        upload.SetResult();
        for (var i = 0; i < 200 && tracker.Busy; i++) await Task.Delay(10);
        Assert.False(tracker.Busy);
    }
}
