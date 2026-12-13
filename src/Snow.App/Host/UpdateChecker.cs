namespace Snow.App;

internal sealed class UpdateChecker(LibraryService library, GameUpdates updates, PlayState play, HostDownloads downloads,
    ISettingsStore settingsStore, Notifications notifications, IReporter reporter, bool verbose, CancellationToken stop)
{
    private readonly TaskCompletionSource _restart = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task RestartRequested => _restart.Task;

    public void RequestRestart() => _restart.TrySetResult();

    public event Action<IReadOnlyList<UpdateNotice>>? UpdatesFound;

    public async Task CheckGamesDailyAsync()
    {
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var (last, known) = UpdateWatch.Last();
            if (known.Count > 0) Report(known);
            var wait = last + UpdateWatch.Interval - DateTimeOffset.Now;
            await Task.Delay(wait > TimeSpan.FromMinutes(3) ? wait : TimeSpan.FromMinutes(3), stop).ConfigureAwait(false);
            while (!stop.IsCancellationRequested)
            {
                var (checkedAt, recorded) = UpdateWatch.Last();
                var due = checkedAt + UpdateWatch.Interval - DateTimeOffset.Now;
                if (due > TimeSpan.Zero)
                {
                    if (recorded.Where(u => !reported.Contains($"{u.GameId}|{u.To}")).ToList() is { Count: > 0 } fresh) Report(fresh);
                    await Task.Delay(due, stop).ConfigureAwait(false);
                    continue;
                }
                IReadOnlyList<UpdateNotice> found;
                try { found = await UpdateWatch.CheckAsync(library, updates, reporter, stop).ConfigureAwait(false); }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (verbose) reporter.Warn($"Update check failed: {ex.Message}");
                    found = Array.Empty<UpdateNotice>();
                }
                if (found.Count > 0) Report(found);
                await Task.Delay(UpdateWatch.Interval, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }

        void Report(IReadOnlyList<UpdateNotice> updates)
        {
            var auto = settingsStore.Load().AutoUpdate;
            foreach (var u in updates)
            {
                reported.Add($"{u.GameId}|{u.To}");
                var running = play.Sessions.Select(r => r.Game.Id == "vu" ? "bf3" : r.Game.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var locked = auto && GameFolderAccess.NeedsPermission(u.Dir);
                if (auto && !locked && !running.Contains(u.GameId))
                {
                    downloads.Jobs.Enqueue(new DownloadJob { Kind = JobKind.Update, Game = u.GameId, Label = u.Name, Automatic = true });
                    reporter.Info($"Updating {u.Name} (auto-update){(u.From is { } from && u.To is { } to ? $": {from} -> {to}" : "")}.");
                }
                else if (UpdateWatch.FirstNotice(u))
                {
                    reporter.Info(UpdateWatch.Describe(u));
                    notifications.Show(NotificationKind.Updates, $"Update for {u.Name}",
                        (u.From is { } from && u.To is { } to ? $"{from} → {to}. " : "") +
                        (locked ? "Snow needs your permission to change its files: click Update on its page in Snow." : $"Run: snow update {u.GameId}"));
                }
            }
            UpdatesFound?.Invoke(updates);
        }
    }

    public async Task CheckSnowDailyAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(5), stop).ConfigureAwait(false);
            string? announced = null;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (await SelfUpdate.CheckAsync(stop).ConfigureAwait(false) is { } release)
                    {
                        var version = release.Version.ToString(3);
                        if (settingsStore.Load().SelfUpdate && !SelfUpdate.IsPackaged && play.Game is null && downloads.Jobs.Jobs.All(j => j.State is not (JobState.Running or JobState.Queued)))
                        {
                            reporter.Info($"Updating Snow {SelfUpdate.CurrentText} -> {version} (selfUpdate).");
                            if (await SelfUpdate.ApplyAsync(release, reporter, stop).ConfigureAwait(false))
                            {
                                notifications.Show(NotificationKind.Updates, $"Snow {version}", SelfUpdate.UpdatedItself);
                                RequestRestart();
                                return;
                            }
                        }
                        else if (announced != version)
                        {
                            announced = version;
                            SelfUpdate.Announce(release);
                            reporter.Info($"Snow {version} is out (you have {SelfUpdate.CurrentText}). Update: snow self-update");
                            notifications.Show(NotificationKind.Updates, $"Snow {version} is out", $"You have {SelfUpdate.CurrentText}. Update it in Snow's settings, or run: snow self-update");
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException && !stop.IsCancellationRequested)
                {
                    if (verbose) reporter.Warn($"Snow update check failed: {ex.Message}");
                }
                await Task.Delay(UpdateWatch.Interval, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
}
