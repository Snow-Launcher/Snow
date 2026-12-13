namespace Snow.App;

internal sealed class HostCommandRunner(GameResolver resolver, Func<LaunchService> launcher, PlayState play, HostDownloads downloads,
    UpdateChecker updates, Action settingsChanged, bool verbose, IReporter hostReporter, CancellationToken hostStop)
{
    private static readonly TimeSpan FollowEvery = TimeSpan.FromSeconds(2);

    private async Task<int> FollowAsync(string dir, CancellationToken cancellationToken)
    {
        try
        {
            while (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(dir)) await Task.Delay(FollowEvery, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (!hostStop.IsCancellationRequested && Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(dir))
        {
            var closed = Snow.Core.Platform.GameProcesses.CloseWindowsUnder(dir);
            hostReporter.Info(closed > 0 ? "Steam stopped the game; asked it to close." : "Steam stopped the game, but it has no window to close.");
            throw;
        }
    }

    private int _running;

    public bool Busy => Volatile.Read(ref _running) > 0;

    public async Task<int> RunAsync(HostCommand c, IReporter reporter, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _running);
        try { return await RunOneAsync(c, reporter, cancellationToken).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _running); }
    }

    private async Task<int> RunOneAsync(HostCommand c, IReporter reporter, CancellationToken cancellationToken)
    {
        var launch = launcher();
        switch (c.Kind)
        {
            case "restart":
                if (play.Game is { } game) { reporter.Warn($"{game.DisplayName} is running; restart Snow after it (snow serve)."); return 1; }
                reporter.Info("Restarting Snow ...");
                updates.RequestRestart();
                return 0;
            case "follow" when c.Dir is not null:
                return await FollowAsync(c.Dir, cancellationToken).ConfigureAwait(false);
            case "settings-changed":
                settingsChanged();
                return 0;
            case "launch-vu":
                return await launch.LaunchVuAsync(new VuLaunchOptions(c.Dir, c.Args ?? "", c.UseLsx, Verbose: verbose, Profile: c.Profile), reporter, cancellationToken)
                    .ConfigureAwait(false) ? 0 : 1;
            case "join-vu" when c.Server is not null:
                return await launch.JoinVuAsync(c.Server, c.Password, c.Spectate, reporter, cancellationToken).ConfigureAwait(false) ? 0 : 1;
            case "bf3" or "solo":
                var soloId = c.Game ?? "bf3";
                var solo = await resolver.ResolveAsync(soloId, reporter, cancellationToken).ConfigureAwait(false);
                if (solo is null) { reporter.Warn($"You don't own {soloId} (or Snow can't resolve it)."); return 1; }
                return await launch.PlaySoloAsync(solo, c.CoopMission, c.Difficulty, c.Profile, reporter, cancellationToken).ConfigureAwait(false) ? 0 : 1;
            case "launch" or "join" when c.Game is not null:
                var profile = await resolver.ResolveAsync(c.Game, reporter, cancellationToken).ConfigureAwait(false);
                if (profile is null) { reporter.Warn($"Could not resolve '{c.Game}' (sign in, or confirm it's owned)."); return 1; }
                if (c.Kind == "launch")
                    return await launch.LaunchAsync(profile, new LaunchOptions(c.Dir, Verbose: verbose, Profile: c.Profile, FromSteam: c.FromSteam), reporter, cancellationToken)
                        .ConfigureAwait(false) ? 0 : 1;
                if (c.Server is null) { reporter.Warn("No server to join."); return 2; }
                return await launch.JoinAsync(profile, c.Server, c.Password, c.Role, viaEaApp: false, verbose, reporter,
                    c.FriendPersonaId, cancellationToken).ConfigureAwait(false) ? 0 : 1;
            case "queue" or HostCommand.QueueBuild when c.Game is not null && Enum.TryParse<JobKind>(c.Job, ignoreCase: true, out var kind):
                return await downloads.QueueAndFollowAsync(new DownloadJob
                {
                    Kind = kind, Game = c.Game, Label = c.Game, Dir = c.Dir, Languages = c.Languages, AllLanguages = c.AllLanguages,
                    Verify = c.Verify, Filter = c.Filter, WithDlcs = c.WithDlcs, Build = c.Build,
                }, reporter, cancellationToken).ConfigureAwait(false);
            case "jobs":
                var jobs = downloads.Jobs.Jobs;
                if (jobs.Count == 0) reporter.Info("No downloads.");
                foreach (var j in jobs) reporter.Info(HostDownloads.Describe(j));
                return 0;
            case "jobs-pause" or "jobs-resume" or "jobs-cancel" when c.Game is not null:
                var queue = downloads.Jobs;
                if (queue.Find(c.Game) is not { } found) { reporter.Warn($"No download for '{c.Game}'. See: snow downloads"); return 1; }
                var done = c.Kind switch { "jobs-pause" => queue.Pause(found.Id), "jobs-resume" => queue.Resume(found.Id), _ => queue.Cancel(found.Id) };
                var verb = c.Kind switch { "jobs-pause" => "paused", "jobs-resume" => "resumed", _ => "cancelled" };
                reporter.Info(done ? $"{found.Label}: {verb}." : $"{found.Label} can't be {verb} now ({found.State.ToString().ToLowerInvariant()}).");
                return done ? 0 : 1;
            default:
                reporter.Warn($"Unknown job '{c.Kind}'.");
                return 2;
        }
    }
}
