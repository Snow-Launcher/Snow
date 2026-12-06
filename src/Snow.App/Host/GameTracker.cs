using System.Collections.Concurrent;
using Snow.Core.Battlelog;
using Snow.Core.Game;

namespace Snow.App;

internal sealed class GameTracker(PlayState play, Func<GameProfile, string, Task> ended, CancellationToken stop)
{
    private static readonly TimeSpan GameStartGrace = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<string, DateTime> _tracking = new();

    public void Track(GameProfile profile, string installDir, bool foundRunning = false) =>
        Track(profile, installDir, () => GameLauncher.IsAnyRunningUnder(installDir), foundRunning);

    public void Track(GameProfile profile, string key, Func<bool> stillRunning, bool foundRunning = false)
    {
        var now = DateTime.UtcNow;
        var isNew = _tracking.TryAdd(key, now);
        if (!isNew) _tracking[key] = now;
        play.Start(profile, foundRunning);
        if (!isNew) return;
        _ = Task.Run(async () =>
        {
            try
            {
                bool InGrace() => _tracking.TryGetValue(key, out var started) && DateTime.UtcNow - started < GameStartGrace;
                await Task.Delay(GameStartGrace, stop).ConfigureAwait(false);
                while (stillRunning() || InGrace()) await Task.Delay(2000, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            finally
            {
                _tracking.TryRemove(key, out _);
                if (!stop.IsCancellationRequested)
                {
                    play.Stop(profile);
                    await ended(profile, key).ConfigureAwait(false);
                }
            }
        });
    }
}
