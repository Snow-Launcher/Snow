using System.Text.Json;
using System.Text.Json.Serialization;
using Snow.Content.Download;
using Snow.Core.Game;

namespace Snow.App;

public enum JobKind { Install, Update, Repair, Dlc, Language, Setup }

public enum JobState { Queued, Running, Paused, Done, Failed }

public sealed record DownloadJob
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public JobKind Kind { get; init; }
    public string Game { get; init; } = "";
    public string Label { get; init; } = "";
    public string? Dir { get; init; }
    public IReadOnlyList<string>? Languages { get; init; }
    public bool AllLanguages { get; init; }
    public bool Verify { get; init; }
    public string? Filter { get; init; }
    public bool Automatic { get; init; }
    public bool WithDlcs { get; init; }
    public bool LeftFilesAlone { get; init; }
    public bool FinishesInstall { get; init; }
    public string? Build { get; init; }

    public JobState State { get; init; }
    public string? Message { get; init; }
    [JsonIgnore] public DownloadStats? Stats { get; init; }
}

public sealed class DownloadJobs : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly GameResolver _resolver;
    private readonly InstallService _installs;
    private readonly InstallLocator _locator;
    private readonly GameLanguageFiles _languageFiles;
    private readonly GameUpdates _updates;
    private readonly IReporter _host;
    private readonly object _gate = new();
    private readonly List<DownloadJob> _jobs = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _running;
    private string? _runningId;
    private bool _pauseRequested;
    private readonly List<Action> _pending = new();
    private readonly object _delivering = new();

    public DownloadJobs(GameResolver resolver, InstallService installs, GameUpdates updates, GameLanguageFiles languageFiles, InstallLocator locator, IReporter host)
    {
        _languageFiles = languageFiles;
        _resolver = resolver;
        _installs = installs;
        _locator = locator;
        _updates = updates;
        _host = host;
        foreach (var job in Load())
            _jobs.Add(job.State == JobState.Running ? job with { State = JobState.Queued } : job);
    }

    public void Start() => _ = RunAsync();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "downloads.json");

    public event Action<DownloadJob>? Changed;

    public event Action<DownloadJob>? Removed;

    public event Action<DownloadJob, bool, string>? Said;

    public IReadOnlyList<DownloadJob> Jobs { get { lock (_gate) return _jobs.ToList(); } }

    public DownloadJob Enqueue(DownloadJob job)
    {
        lock (_gate)
        {
            if (_jobs.FirstOrDefault(j => j.Kind == job.Kind && string.Equals(j.Game, job.Game, StringComparison.OrdinalIgnoreCase) && j.Filter == job.Filter &&
                                          j.State is JobState.Queued or JobState.Running or JobState.Paused) is { } existing)
                return existing;
            foreach (var failed in _jobs.Where(j => j.State == JobState.Failed && Replaces(job, j)).ToList())
            {
                _jobs.Remove(failed);
                Raise(() => Removed?.Invoke(failed));
            }
            _jobs.Add(job with { State = JobState.Queued });
            Save();
        }
        Flush();
        _wake.Release();
        return job;
    }

    public DownloadJob? Find(string gameOrId)
    {
        lock (_gate) return Find(_jobs, gameOrId);
    }

    internal static DownloadJob? Find(IReadOnlyList<DownloadJob> jobs, string gameOrId)
    {
        var name = GameResolver.Loose(gameOrId);
        return jobs.LastOrDefault(j => j.Id == gameOrId || string.Equals(j.Game, gameOrId, StringComparison.OrdinalIgnoreCase))
            ?? (name.Length == 0 ? null : jobs.LastOrDefault(j => GameResolver.Loose(j.Label) == name || GameResolver.Loose(j.Game) == name));
    }

    public bool Pause(string id)
    {
        lock (_gate)
        {
            var index = _jobs.FindIndex(j => j.Id == id);
            if (index < 0 || _jobs[index].State is not (JobState.Queued or JobState.Running)) return false;
            if (_runningId == id) { _pauseRequested = true; _running?.Cancel(); }
            else Update(index, j => j with { State = JobState.Paused, Message = "Paused" });
        }
        Flush();
        return true;
    }

    public bool Resume(string id)
    {
        lock (_gate)
        {
            var index = _jobs.FindIndex(j => j.Id == id);
            if (index < 0 || _jobs[index].State is not (JobState.Paused or JobState.Failed)) return false;
            Update(index, Requeued);
        }
        Flush();
        _wake.Release();
        return true;
    }

    public static DownloadJob Requeued(DownloadJob job) => job with { State = JobState.Queued, Message = "Waiting", LeftFilesAlone = false };

    internal static bool Replaces(DownloadJob job, DownloadJob failed) =>
        string.Equals(failed.Game, job.Game, StringComparison.OrdinalIgnoreCase) && failed.Filter == job.Filter &&
        (failed.Kind == job.Kind || (failed.FinishesInstall && job.Kind is JobKind.Install or JobKind.Repair));

    internal static DownloadJob OnlySetupLeft(DownloadJob job, string dir) => job with { Kind = JobKind.Setup, Dir = dir, FinishesInstall = true };

    public static bool Blocks(DownloadJob job) =>
        job is { State: JobState.Failed, LeftFilesAlone: false } and ({ Kind: JobKind.Install or JobKind.Update or JobKind.Repair } or { FinishesInstall: true });

    public int DismissFailed()
    {
        List<DownloadJob> gone;
        lock (_gate)
        {
            gone = _jobs.Where(j => j.State == JobState.Failed && !Blocks(j)).ToList();
            if (gone.Count == 0) return 0;
            _jobs.RemoveAll(gone.Contains);
            Save();
        }
        foreach (var job in gone) Removed?.Invoke(job);
        return gone.Count;
    }

    public bool Cancel(string id)
    {
        lock (_gate)
        {
            var index = _jobs.FindIndex(j => j.Id == id);
            if (index < 0) return false;
            var gone = _jobs[index];
            if (_runningId == id) { _pauseRequested = false; _running?.Cancel(); }
            else DeleteDownloaded(gone);
            _jobs.RemoveAt(index);
            Save();
            Raise(() => Removed?.Invoke(gone));
        }
        Flush();
        return true;
    }

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            DownloadJob? next;
            lock (_gate) next = _jobs.FirstOrDefault(j => j.State == JobState.Queued);
            if (next is null)
            {
                try { await _wake.WaitAsync(_stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                continue;
            }

            using var run = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            lock (_gate)
            {
                if (!StillQueued(_jobs, next.Id)) continue;
                _running = run;
                _runningId = next.Id;
                _pauseRequested = false;
                Set(next.Id, j => j with { State = JobState.Running, Message = "Starting" });
            }
            Flush();

            bool ok;
            try { ok = await ExecuteAsync(next, run.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { ok = false; }
            catch (Exception ex) { ErrorLog.Write($"download job {next.Label} failed", ex); Tell(next, true, ex.Message); ok = false; }

            lock (_gate)
            {
                var paused = run.IsCancellationRequested && _pauseRequested;
                _running = null;
                _runningId = null;
                if (ok)
                {
                    LedgerFor(next)?.Forget();
                    Set(next.Id, j => j with { State = JobState.Done, Message = "Done" });
                    if (_jobs.FirstOrDefault(j => j.Id == next.Id) is { } done)
                    {
                        _jobs.Remove(done);
                        Save();
                        Raise(() => Removed?.Invoke(done));
                    }
                }
                else if (_stop.IsCancellationRequested) Set(next.Id, j => j with { State = JobState.Queued });
                else if (paused) Set(next.Id, j => j with { State = JobState.Paused, Message = "Paused" });
                else if (run.IsCancellationRequested) DeleteDownloaded(next);
                else Set(next.Id, j => j with { State = JobState.Failed });
            }
            Flush();
            if (_stop.IsCancellationRequested) return;
        }
    }

    public static bool StillQueued(IEnumerable<DownloadJob> jobs, string id) => jobs.Any(j => j.Id == id && j.State == JobState.Queued);

    private async Task<bool> ExecuteAsync(DownloadJob job, CancellationToken cancellationToken)
    {
        var reporter = new JobReporter(this, job);
        var progress = new Progress(this, job.Id);
        var profile = await _resolver.ResolveAsync(job.Game, reporter, cancellationToken).ConfigureAwait(false);
        if (profile is null) { reporter.Warn($"No game '{job.Game}'."); return false; }
        if (job.Label != profile.DisplayName)
        {
            lock (_gate) Set(job.Id, j => j with { Label = profile.DisplayName });
            Flush();
        }
        var service = _installs;
        var install = _locator.Locate(profile, job.Kind == JobKind.Install ? null : job.Dir);
        switch (job.Kind)
        {
            case JobKind.Install:
                string? downloadedTo = null;
                var installed = await WithVeniceUnleashedAsync(profile, false, await service.InstallGameAsync(profile, job.Dir, new DownloadSettings(Verify: job.Verify, Languages: job.Languages, AllLanguages: job.AllLanguages, Ledger: LedgerFor(job), WithDlcs: job.WithDlcs, Build: job.Build),
                    reporter, progress, dir => downloadedTo = dir, cancellationToken).ConfigureAwait(false), reporter, cancellationToken).ConfigureAwait(false);
                if (downloadedTo is { } downloaded && !cancellationToken.IsCancellationRequested) KeepDownload(job, downloaded);
                return installed;
            case JobKind.Update when install is not null:
                return NoteUntouched(job, install.InstallDir,
                    await _updates.UpdateGameAsync(profile, install.InstallDir, new DownloadSettings(Verify: job.Verify, Build: job.Build), reporter, progress, cancellationToken).ConfigureAwait(false));
            case JobKind.Repair when install is not null:
                return await WithVeniceUnleashedAsync(profile, true, NoteUntouched(job, install.InstallDir,
                    await _updates.RepairAsync(profile, install.InstallDir, reporter, progress, cancellationToken).ConfigureAwait(false)), reporter, cancellationToken).ConfigureAwait(false);
            case JobKind.Language when install is not null && job.Filter is { Length: > 0 } locale:
                return await _languageFiles.AddLanguageAsync(profile, install.InstallDir, locale, new DownloadSettings(Verify: job.Verify, Ledger: LedgerFor(job)), reporter, progress, cancellationToken).ConfigureAwait(false);
            case JobKind.Setup when install is not null:
                if (!await service.SetupAsync(profile, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false)) return false;
                if (!job.FinishesInstall) return true;
                return await WithVeniceUnleashedAsync(profile, false, !job.WithDlcs || await service.InstallDlcsAsync(profile, install.InstallDir, null,
                    new DownloadSettings(Verify: job.Verify), reporter, progress, cancellationToken).ConfigureAwait(false), reporter, cancellationToken).ConfigureAwait(false);
            case JobKind.Dlc when install is not null:
                return await service.InstallDlcsAsync(profile, install.InstallDir, job.Filter, new DownloadSettings(Verify: job.Verify, Ledger: LedgerFor(job)), reporter, progress, cancellationToken).ConfigureAwait(false);
            default:
                reporter.Warn($"{profile.DisplayName} isn't installed.");
                return false;
        }
    }

    private void KeepDownload(DownloadJob job, string dir)
    {
        LedgerFor(job)?.Forget();
        lock (_gate) Set(job.Id, j => OnlySetupLeft(j, dir));
        Flush();
    }

    private bool NoteUntouched(DownloadJob job, string dir, bool ok)
    {
        if (!ok && InstalledBuild.Read(dir).Unfinished is null)
            lock (_gate) Set(job.Id, j => j with { LeftFilesAlone = true });
            Flush();
        return ok;
    }

    private async Task<bool> WithVeniceUnleashedAsync(GameProfile profile, bool repair, bool ok, IReporter reporter, CancellationToken cancellationToken)
    {
        if (ok && profile.Id == KnownGames.Bf3.Alias) await _installs.AddVeniceUnleashedAsync(repair, reporter, cancellationToken).ConfigureAwait(false);
        return ok;
    }

    public static bool CancelDeletesFiles(DownloadJob job) => job.Kind is JobKind.Install or JobKind.Dlc or JobKind.Language;

    public static long DownloadedBytes(DownloadJob job) => LedgerFor(job)?.BytesOnDisk() ?? 0;

    private static DownloadLedger? LedgerFor(DownloadJob job) => CancelDeletesFiles(job) ? DownloadLedger.ForJob(job.Id) : null;

    private void DeleteDownloaded(DownloadJob job)
    {
        if (LedgerFor(job) is not { } ledger) return;
        var problems = ledger.DeleteFiles();
        if (problems.Count == 0) { Tell(job, false, "Cancelled; its downloaded files are deleted."); return; }
        Tell(job, true, $"Cancelled, but {problems.Count} file(s) couldn't be deleted: {string.Join("; ", problems.Take(3))}");
    }

    private void Tell(DownloadJob job, bool warning, string message)
    {
        if (warning) _host.Warn($"[{job.Label}] {message}"); else _host.Info($"[{job.Label}] {message}");
        lock (_gate) Set(job.Id, j => j with { Message = message });
        Flush();
        Said?.Invoke(job, warning, message);
    }

    private void Set(string id, Func<DownloadJob, DownloadJob> change)
    {
        var index = _jobs.FindIndex(j => j.Id == id);
        if (index >= 0) Update(index, change);
    }

    private void Update(int index, Func<DownloadJob, DownloadJob> change)
    {
        var before = _jobs[index];
        _jobs[index] = change(before);
        var after = _jobs[index];
        if (before.State != after.State) Save();
        Raise(() => Changed?.Invoke(after));
    }

    private void Raise(Action notify) => _pending.Add(notify);

    private void Flush()
    {
        lock (_delivering)
        {
            List<Action> due;
            lock (_gate)
            {
                if (_pending.Count == 0) return;
                due = [.. _pending];
                _pending.Clear();
            }
            foreach (var notify in due) notify();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Snow.Core.IO.AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(_jobs.Where(j => j.State != JobState.Done).ToList(), Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static DownloadJob? BlockingLaunch(string gameId, string? installDir) => BlockingLaunch(Load(), gameId, installDir);

    public static DownloadJob? BlockingLaunch(IEnumerable<DownloadJob> jobs, string gameId, string? installDir) =>
        jobs.FirstOrDefault(j => (string.Equals(j.Game, gameId, StringComparison.OrdinalIgnoreCase)
                                  || (installDir is not null && j.Dir is { Length: > 0 } dir && SameDir(dir, installDir)))
                                 && (j.State is JobState.Queued or JobState.Running or JobState.Paused
                                     || (Blocks(j) && (j.Kind == JobKind.Install || j.FinishesInstall || installDir is null
                                                       || InstalledBuild.Read(installDir).Unfinished is not null))));

    public static string BlockedText(DownloadJob job, string name)
    {
        var what = job.Kind switch
        {
            JobKind.Install => "installing",
            JobKind.Update => "updating",
            JobKind.Repair => "repairing",
            JobKind.Dlc => "downloading DLC for",
            JobKind.Setup => "setting up",
            _ => "downloading a language for",
        };
        return job.State switch
        {
            JobState.Failed when job.FinishesInstall => $"{name} can't start yet: it's downloaded, but setting it up didn't finish. Retry it in Downloads; that runs only the setup.",
            JobState.Failed => $"{name} can't start: {what[..1].ToUpperInvariant()}{what[1..]} it failed and left its files half replaced. Retry or remove it in Downloads first.",
            JobState.Paused => $"{name} can't start while Snow is {what} it (paused). Finish or cancel it in Downloads first.",
            _ => $"{name} can't start while Snow is {what} it. Wait until it's done, or cancel it in Downloads.",
        };
    }

    private static bool SameDir(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static List<DownloadJob> Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<DownloadJob>>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new List<DownloadJob>();
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_gate) Save();
        _stop.Dispose();
        _wake.Dispose();
    }

    private sealed class JobReporter(DownloadJobs queue, DownloadJob job) : IReporter
    {
        public void Info(string message) => queue.Tell(job, false, message);
        public void Warn(string message) => queue.Tell(job, true, message);
    }

    private sealed class Progress(DownloadJobs queue, string id) : IProgress<DownloadStats>
    {
        private DateTime _last;
        public void Report(DownloadStats value)
        {
            var now = DateTime.UtcNow;
            if (now - _last < TimeSpan.FromMilliseconds(250) && value.FilesDone < value.FilesTotal) return;
            _last = now;
            lock (queue._gate) queue.Set(id, j => j with { Stats = value });
            queue.Flush();
        }
    }
}
