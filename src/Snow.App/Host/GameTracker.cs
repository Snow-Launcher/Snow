using System.Collections.Concurrent;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

internal sealed class GameTracker(PlayState play, Func<GameProfile, string, Task> ended, CancellationToken stop,
    TimeSpan? startGrace = null, TimeSpan? checkEvery = null)
{
    private readonly TimeSpan _startGrace = startGrace ?? TimeSpan.FromSeconds(15);
    private readonly TimeSpan _checkEvery = checkEvery ?? TimeSpan.FromSeconds(2);

    private readonly ConcurrentDictionary<string, DateTime> _tracking = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GameProfile>> _profiles = new(StringComparer.OrdinalIgnoreCase);

    private int _atWork;

    public bool Busy => Volatile.Read(ref _atWork) > 0;

    public bool IsTracking(string key) => _tracking.ContainsKey(Key(key));

    public void Track(GameProfile profile, string installDir, bool foundRunning = false)
    {
        var standIns = new LeftStandIns(installDir);
        Track(profile, installDir, () =>
        {
            standIns.Note();
            return GameLauncher.IsAnyRunningUnder(installDir);
        }, foundRunning, () => standIns.Close());
    }

    public void Track(GameProfile profile, string key, Func<bool> stillRunning, bool foundRunning = false, Action? over = null)
    {
        key = Key(key);
        var now = DateTime.UtcNow;
        _profiles.GetOrAdd(key, _ => new(StringComparer.OrdinalIgnoreCase))[profile.Id] = profile;
        var isNew = _tracking.TryAdd(key, now);
        if (!isNew) _tracking[key] = now;
        play.Start(profile, foundRunning);
        if (!isNew) return;
        Interlocked.Increment(ref _atWork);
        _ = Task.Run(async () =>
        {
            try
            {
                bool InGrace() => _tracking.TryGetValue(key, out var started) && DateTime.UtcNow - started < _startGrace;
                while (stillRunning() || InGrace()) await Task.Delay(_checkEvery, stop).ConfigureAwait(false);
                over?.Invoke();
            }
            catch (OperationCanceledException) { }
            finally
            {
                try
                {
                    _tracking.TryRemove(key, out _);
                    var started = _profiles.TryRemove(key, out var all) ? all.Values.ToList() : [profile];
                    if (!stop.IsCancellationRequested)
                    {
                        foreach (var p in started) play.Stop(p);
                        await ended(profile, key).ConfigureAwait(false);
                    }
                }
                finally { Interlocked.Decrement(ref _atWork); }
            }
        });
    }

    private static string Key(string key) => key.TrimEnd('\\', '/');
}
