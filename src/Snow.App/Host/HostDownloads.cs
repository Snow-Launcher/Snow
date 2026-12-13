using Snow.Core.Game;

namespace Snow.App;

internal sealed class HostDownloads(GameResolver resolver, InstallService installs, GameUpdates updates, GameLanguageFiles languageFiles, InstallLocator locator, Notifications notifications, IReporter reporter) : IDisposable
{
    private DownloadJobs? _jobs;

    public DownloadJobs Jobs => _jobs ??= Create();

    public bool Created => _jobs is not null;

    private DownloadJobs Create()
    {
        var queue = new DownloadJobs(resolver, installs, updates, languageFiles, locator, reporter);
        queue.Changed += j =>
        {
            if (j.State == JobState.Done)
                notifications.Show(NotificationKind.Downloads, j.Kind switch
                {
                    JobKind.Install => $"{j.Label} is installed",
                    JobKind.Update => $"{j.Label} is updated",
                    JobKind.Repair => $"{j.Label} is repaired",
                    JobKind.Language => $"{j.Label} downloaded",
                    JobKind.Setup => $"{j.Label} is set up",
                    _ => $"{j.Label}: DLCs installed",
                }, j.Kind == JobKind.Update && j.Automatic ? "Updated automatically. Ready to play." : "Ready to play.", j.Game);
            else if (j.State == JobState.Failed)
                notifications.Show(NotificationKind.Downloads, $"{j.Label}: {j.Kind.ToString().ToLowerInvariant()} failed",
                    j.Message is { Length: > 0 } m ? m : "See: snow downloads", j.Game);
        };
        queue.Start();
        return queue;
    }

    public static string Describe(DownloadJob j)
    {
        var progress = j.Stats is { BytesTotal: > 0 } s ? $" · {100.0 * s.BytesDone / s.BytesTotal:0}% ({DiskSpace.Human(s.BytesDone)} of {DiskSpace.Human(s.BytesTotal)})" : "";
        return $"{j.Label} · {j.Kind.ToString().ToLowerInvariant()} · {j.State.ToString().ToLowerInvariant()}{progress}{(j.Message is { Length: > 0 } m && j.State != JobState.Running ? $" · {m}" : "")}";
    }

    private static readonly TimeSpan EndNotice = TimeSpan.FromSeconds(5);

    public async Task<int> QueueAndFollowAsync(DownloadJob request, IReporter follower, CancellationToken watching)
    {
        var downloads = Jobs;
        var followed = request.Id;
        var ended = new TaskCompletionSource<JobState?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnSaid(DownloadJob j, bool warning, string message)
        {
            if (j.Id != followed) return;
            if (warning) follower.Warn(message); else follower.Info(message);
        }
        void OnChanged(DownloadJob j)
        {
            if (j.Id != followed) return;
            if (j.Stats is { } stats && follower is IProgressReporter p) p.Progress(stats);
            if (j.State is JobState.Done or JobState.Failed or JobState.Paused) ended.TrySetResult(j.State);
        }
        void OnRemoved(DownloadJob j)
        {
            if (j.Id == followed) ended.TrySetResult(j.State == JobState.Done ? JobState.Done : null);
        }
        downloads.Said += OnSaid;
        downloads.Changed += OnChanged;
        downloads.Removed += OnRemoved;
        try
        {
            var job = downloads.Enqueue(request);
            followed = job.Id;
            if (request.Build is not null && job.Build != request.Build)
            {
                follower.Warn($"{job.Label} already has a download of another build. Finish or cancel it first: snow downloads");
                return 1;
            }
            if (job.State == JobState.Paused)
            {
                follower.Warn($"{job.Label} is paused. Resume it in Downloads.");
                return FollowExit(JobState.Paused);
            }
            if (downloads.Jobs.Where(j => j.State is JobState.Queued or JobState.Running).TakeWhile(j => j.Id != job.Id).Count() is > 0 and var ahead)
                follower.Info($"Queued behind {ahead} other download(s).");
            while (!ended.Task.IsCompleted && downloads.Jobs.Any(j => j.Id == job.Id))
            {
                await Task.WhenAny(ended.Task, Task.Delay(1000, watching)).ConfigureAwait(false);
                if (!ended.Task.IsCompleted) watching.ThrowIfCancellationRequested();
            }
            await Task.WhenAny(ended.Task, Task.Delay(EndNotice, watching)).ConfigureAwait(false);
            var state = ended.Task.IsCompleted ? await ended.Task.ConfigureAwait(false) : null;
            if (state is null) follower.Warn($"{job.Label}: cancelled.");
            return FollowExit(state);
        }
        catch (OperationCanceledException) { return 130; }
        finally
        {
            downloads.Said -= OnSaid;
            downloads.Changed -= OnChanged;
            downloads.Removed -= OnRemoved;
        }
    }

    public static int FollowExit(JobState? ended) => ended switch
    {
        JobState.Done => 0,
        JobState.Paused => 3,
        _ => 1,
    };

    public void Dispose() => _jobs?.Dispose();
}
