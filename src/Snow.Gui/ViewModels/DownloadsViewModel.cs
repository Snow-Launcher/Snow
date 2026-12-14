using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Snow.App;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class DownloadRowViewModel : ObservableObject
{
    private Snow.App.DownloadJob _job;
    private double _speed;
    private double _writeSpeed;
    private long _lastReceived;
    private long _lastBytes;
    private DateTime _lastAt;

    public DownloadRowViewModel(Snow.App.DownloadJob job, Bitmap? cover, Command pause, Command resume, Command cancel)
    {
        _job = job;
        Cover = cover;
        PauseCommand = pause;
        ResumeCommand = resume;
        CancelCommand = cancel;
    }

    public string Id => _job.Id;
    public Snow.App.DownloadJob Job => _job;
    public Bitmap? Cover { get; }
    public string Name => _job.Label;
    public string Kind => _job.Kind == JobKind.Dlc ? "DLC" : _job.Kind.ToString();
    public bool Automatic => _job.Automatic;
    public JobState State => _job.State;
    public bool IsRunning => State == JobState.Running;
    public bool IsQueued => State == JobState.Queued;
    public bool IsPaused => State == JobState.Paused;
    public bool IsDone => State == JobState.Done;
    public bool IsFailed => State == JobState.Failed;

    public double Percent => _job.Stats is { BytesTotal: > 0 } s ? 100.0 * s.BytesDone / s.BytesTotal : 0;
    public string PercentText => $"{Percent:0}%";
    public string SizeText => _job.Stats is { BytesTotal: > 0 } s ? $"{DiskSpace.Human(s.BytesDone)} of {DiskSpace.Human(s.BytesTotal)}" : "";
    public string SpeedText => _speed > 0 ? $"{DiskSpace.Human((long)_speed)}/s" : "";

    public string TimeLeftText
    {
        get
        {
            if (_writeSpeed <= 0 || _job.Stats is not { BytesTotal: > 0 } s) return "";
            var left = TimeSpan.FromSeconds((s.BytesTotal - s.BytesDone) / _writeSpeed);
            return left.TotalMinutes < 1 ? "Less than a minute left"
                : left.TotalHours < 1 ? $"About {Math.Ceiling(left.TotalMinutes):0} min left"
                : $"About {left.TotalHours:0.#} h left";
        }
    }

    public string Detail => State switch
    {
        JobState.Paused when SizeText.Length > 0 => $"{SizeText} done",
        JobState.Failed => _job.Message ?? "Failed",
        _ when SizeText.Length > 0 && !IsRunning => SizeText,
        _ => _job.Message ?? "",
    };

    public string StateText => State switch
    {
        JobState.Queued => "Queued",
        JobState.Paused => "Paused",
        JobState.Done => "Done",
        JobState.Failed => "Failed",
        _ => "",
    };

    public Command PauseCommand { get; }
    public Command ResumeCommand { get; }
    public Command CancelCommand { get; }

    public void Update(Snow.App.DownloadJob job)
    {
        var now = DateTime.UtcNow;
        if (job.Stats is { } s && job.State == JobState.Running)
        {
            if (_lastAt != default)
            {
                var seconds = Math.Max(0.05, (now - _lastAt).TotalSeconds);
                _speed = Smoothed(_speed, s.BytesReceived - _lastReceived, seconds);
                _writeSpeed = Smoothed(_writeSpeed, s.BytesDone - _lastBytes, seconds);
            }
            _lastReceived = s.BytesReceived;
            _lastBytes = s.BytesDone;
            _lastAt = now;
        }
        else _speed = _writeSpeed = 0;
        _job = job;
        OnPropertyChanged(string.Empty);
    }

    private static double Smoothed(double speed, long bytes, double seconds) =>
        bytes <= 0 ? speed : speed <= 0 ? bytes / seconds : speed * 0.8 + bytes / seconds * 0.2;
}

public sealed record SpeedOption(string Label, long BytesPerSecond, bool Chosen, Command Choose);

public sealed class DownloadsViewModel : ObservableObject
{
    private static readonly long[] Speeds = { 0, 2_000_000, 5_000_000, 10_000_000, 25_000_000, 50_000_000 };

    private readonly AppHost _host;
    private readonly ISettingsStore _settings;
    private readonly AppUi _ui;
    private readonly Dictionary<string, Bitmap?> _covers = new(StringComparer.OrdinalIgnoreCase);
    private DownloadRowViewModel? _active;

    public DownloadsViewModel(AppHost host, ISettingsStore settings, AppUi ui)
    {
        _host = host;
        _settings = settings;
        _ui = ui;
        ClearCommand = new Command(Clear);
        host.Changed += Reload;
        host.DownloadChanged += OnJobChanged;
        host.DownloadRemoved += OnJobRemoved;
    }

    public DownloadRowViewModel? Active
    {
        get => _active;
        private set
        {
            if (!Set(ref _active, value)) return;
            OnPropertyChanged(nameof(HasActive));
            OnPropertyChanged(nameof(ActivePercent));
            OnPropertyChanged(nameof(ActiveSweep));
        }
    }
    public bool HasActive => Active is not null;

    public ObservableCollection<DownloadRowViewModel> UpNext { get; } = new();
    public bool HasUpNext => UpNext.Count > 0;

    public ObservableCollection<DownloadRowViewModel> Finished { get; } = new();
    public bool HasFinished => Finished.Count > 0;

    public bool IsEmpty => !HasActive && !HasUpNext && !HasFinished;

    public string EmptyText => _host.External
        ? "Downloads run in the Snow started in a terminal (snow serve). See them with: snow downloads"
        : "Nothing is downloading. Installs, updates and repairs show up here.";

    public Command ClearCommand { get; }

    public string LimitText => Human(_settings.Load().DownloadLimit);
    public string PlayingLimitText => _settings.Load() is { DownloadLimitPlaying: > 0 } s ? Human(s.DownloadLimitPlaying) : "Same";
    public IReadOnlyList<SpeedOption> LimitOptions => Options(false);
    public IReadOnlyList<SpeedOption> PlayingLimitOptions => Options(true);

    private List<SpeedOption> Options(bool playing)
    {
        var s = _settings.Load();
        var current = playing ? s.DownloadLimitPlaying : s.DownloadLimit;
        return Speeds.Select(b => new SpeedOption(b == 0 ? (playing ? "Same as always" : "No limit") : Human(b), b, b == current,
            new Command(() => SetLimit(playing, b)))).ToList();
    }

    private void SetLimit(bool playing, long bytes)
    {
        _settings.Update(s => playing ? s with { DownloadLimitPlaying = bytes } : s with { DownloadLimit = bytes });
        UiTask.Run(AppHost.SettingsChangedAsync());
        foreach (var name in new[] { nameof(LimitText), nameof(PlayingLimitText), nameof(LimitOptions), nameof(PlayingLimitOptions) }) OnPropertyChanged(name);
    }

    private static string Human(long bytesPerSecond) => bytesPerSecond <= 0 ? "None" : $"{bytesPerSecond / 1_000_000.0:0.#} MB/s";

    public void Reload()
    {
        if (_host.Host is { } host) Show(host.Downloads.Jobs);
        else
        {
            Active = null;
            UpNext.Clear();
            Changed();
        }
    }

    public void Show(IReadOnlyList<Snow.App.DownloadJob> jobs)
    {
        var open = jobs.Where(j => j.State is JobState.Running or JobState.Queued or JobState.Paused).ToList();
        var running = open.FirstOrDefault(j => j.State == JobState.Running);
        Active = running is null ? null : Row(running, Active);
        var rest = open.Where(j => j != running).ToList();
        UpNext.Clear();
        foreach (var j in rest) UpNext.Add(Row(j, null));
        foreach (var j in open) RemoveFinished(j.Id);
        foreach (var j in jobs.Where(j => j.State is JobState.Done or JobState.Failed)) AddFinished(j);
        Changed();
    }

    private void OnJobRemoved(Snow.App.DownloadJob job)
    {
        if (job.State != JobState.Done) RemoveFinished(job.Id);
        Reload();
    }

    private void RemoveFinished(string id)
    {
        if (Finished.FirstOrDefault(f => f.Id == id) is { } row) Finished.Remove(row);
    }

    private void OnJobChanged(Snow.App.DownloadJob job)
    {
        if (Active is { } active && active.Id == job.Id && job.State == JobState.Running)
        {
            active.Update(job);
            OnPropertyChanged(nameof(ActivePercent));
            OnPropertyChanged(nameof(ActiveSweep));
            return;
        }
        if (job.State is JobState.Done or JobState.Failed) AddFinished(job);
        Reload();
    }

    private void AddFinished(Snow.App.DownloadJob job)
    {
        if (Finished.FirstOrDefault(f => f.Id == job.Id) is not { } row)
        {
            Finished.Insert(0, Row(job, null));
            return;
        }
        if (row.State == job.State && row.Job.Message == job.Message) return;
        Finished.Move(Finished.IndexOf(row), 0);
        row.Update(job);
    }

    private DownloadRowViewModel Row(Snow.App.DownloadJob job, DownloadRowViewModel? existing)
    {
        if (existing is not null && existing.Id == job.Id) { existing.Update(job); return existing; }
        var row = new DownloadRowViewModel(job, Cover(job.Game),
            new Command(() => _host.Host?.Downloads.Pause(job.Id)),
            new Command(() => _host.Host?.Downloads.Resume(job.Id)),
            new Command(() => UiTask.Run(CancelAsync(job))));
        row.Update(job);
        return row;
    }

    private async Task CancelAsync(Snow.App.DownloadJob job)
    {
        var what = job.Kind switch { JobKind.Install => "install", JobKind.Update => "update", JobKind.Repair => "repair", JobKind.Setup => "setup", _ => "download" };
        var text = Snow.App.DownloadJobs.CancelDeletesFiles(job)
            ? await Task.Run(() => Snow.App.DownloadJobs.DownloadedBytes(job)) is var bytes && bytes > 0
                ? $"It stops, and the {Snow.App.DiskSpace.Human(bytes)} downloaded so far are deleted. To get it later, start it again from the beginning. Pause keeps them instead."
                : "It stops and leaves Downloads. Nothing has been downloaded yet."
            : $"It stops and leaves Downloads. The game keeps its files as they are; run the {what} again to finish it.";
        if (await _ui.AskAsync($"Cancel the {what} of {job.Label}?", text,
                new DialogChoice("Keep going"), new DialogChoice("Cancel it", Danger: true)) != "Cancel it") return;
        _host.Host?.Downloads.Cancel(job.Id);
    }

    private void Clear()
    {
        var blocking = _host.Host?.Downloads.Jobs.Where(Snow.App.DownloadJobs.Blocks).Select(j => j.Id).ToHashSet() ?? new HashSet<string>();
        _host.Host?.Downloads.DismissFailed();
        foreach (var row in Finished.Where(r => !blocking.Contains(r.Id)).ToList()) Finished.Remove(row);
        Changed();
    }

    public double? ActivePercent => Active is { } a ? a.Percent : null;

    public double ActiveSweep => Math.Max(6, 3.6 * (ActivePercent ?? 0));

    private Bitmap? Cover(string game)
    {
        var slug = KnownGames.ByAlias(game)?.Slug ?? game;
        if (_covers.TryGetValue(slug, out var cached)) return cached;
        var file = Path.Combine(LibraryService.DefaultArtDirectory, slug, "cover.jpg");
        Bitmap? cover = null;
        try { if (File.Exists(file)) cover = Bitmap.DecodeToWidth(File.OpenRead(file), 200); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { }
        return _covers[slug] = cover;
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasUpNext));
        OnPropertyChanged(nameof(HasFinished));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }
}
