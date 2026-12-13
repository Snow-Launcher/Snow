using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Snow.App;
using Snow.Core.Game;
using Snow.Core.Battlelog;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record PlayOption(string Label, string? Detail, bool IsDefault, Command Run);

public sealed record LanguageOption(string Locale, string Label, bool Installed, bool Downloading = false)
{
    public override string ToString() => Installed ? Label : Downloading ? $"{Label} (downloading)" : $"{Label} (download)";
}

public sealed class ServerRowViewModel(ServerRef server, bool favorite, Command join, Command? open = null) : ObservableObject
{
    private GameServer? _live;
    private bool _checked;

    public string Name => _live?.DisplayName ?? server.Name ?? server.Guid;
    public bool IsFavorite => favorite;

    public string Detail => _live is { } s ? string.Join(" · ", new[] { s.ModeLabel, s.MapLabel ?? s.Map }.Where(x => !string.IsNullOrEmpty(x)))
        : _checked ? "Not listed right now: empty or offline" : "Checking ...";
    public string Players => _live is { } s ? $"{s.Players}" : "";
    public string MaxPlayers => _live is { } s ? $"/{s.MaxPlayers}" : "";
    public bool IsFull => _live is { } s && s.Players >= s.MaxPlayers;
    public bool HasPassword => _live?.Password == true;
    public string? Friend => _live is { Friends.Count: > 0 } s ? s.Friends[0] : null;
    public bool HasFriend => Friend is not null;
    private bool _joining;
    public bool IsJoining { get => _joining; set { if (Set(ref _joining, value)) { OnPropertyChanged(nameof(JoinText)); OnPropertyChanged(nameof(CanJoin)); } } }
    public bool CanJoin => !IsJoining;
    public string JoinText => IsJoining ? "Joining ..." : IsFull ? "Queue" : "Join";
    public Command JoinCommand => join;

    public Command? OpenCommand => open;
    public string Guid => server.Guid;

    public GameServer? Live
    {
        get => _live;
        set
        {
            _live = value;
            _checked = true;
            OnPropertyChanged(string.Empty);
        }
    }
}

public sealed class DlcRow(DlcStatus status, string name, Command install, Command uninstall) : ObservableObject
{
    private Snow.App.DownloadJob? _job;
    private Avalonia.Media.Imaging.Bitmap? _picture;

    public DlcStatus Status => status;

    public Avalonia.Media.Imaging.Bitmap? Picture
    {
        get => _picture;
        set { if (Set(ref _picture, value)) OnPropertyChanged(nameof(HasPicture)); }
    }

    public bool HasPicture => Picture is not null;
    public string Name => name;
    public bool Installed => status.Installed;
    public Command Install => install;
    public Command Uninstall => uninstall;

    public Snow.App.DownloadJob? Job
    {
        get => _job;
        set
        {
            _job = value;
            OnPropertyChanged(string.Empty);
        }
    }

    public bool InQueue => Job is not null;
    public bool ShowInstall => !Installed && !InQueue;
    public bool ShowInstalled => Installed && !InQueue;
    public bool ShowUninstall => ShowInstalled && (!status.InBase || status.HasOldCopy);
    public string InstalledText => status.HasOldCopy ? "Part of the game, old copy left" : status.InBase ? "Part of the game" : "Installed";

    public string QueueText => Job switch
    {
        { State: JobState.Paused } => "Paused",
        { State: JobState.Running, Stats: { BytesTotal: > 0 } s } => $"Downloading {100.0 * s.BytesDone / s.BytesTotal:0}%",
        { State: JobState.Running } => "Starting ...",
        { State: JobState.Queued } => "Queued",
        _ => "",
    };
}

public sealed class GameViewModel : ObservableObject
{
    private readonly GameTileViewModel _tile;
    private readonly AppHost _host;
    private readonly AppUi _ui;
    private readonly GuiReporter _reporter;
    private readonly ISettingsStore _settings;
    private readonly LaunchProfiles _profiles;
    private readonly LibraryService _library;
    private readonly ServerListCache _servers;
    private readonly GameMove _move;
    private readonly GameUninstall _uninstall;
    private readonly GameFolderAccess _folderAccess;
    private readonly DlcCache _dlcs;
    private readonly JoinStatusViewModel _join;
    private Bitmap? _keyArt;
    private string? _busy;
    private LanguageOption? _language;
    private bool _cloudSaves;
    private Task? _loading;

    public GameViewModel(GameTileViewModel tile, Action back, AppHost host, AppUi ui, GuiReporter reporter, ISettingsStore settings,
        LaunchProfiles profiles, LibraryService library, ServerListCache servers, GameMove move, GameUninstall uninstall, DlcCache dlcs, JoinStatusViewModel join, MapDlcCheck mapCheck, AppNavigation navigation, ServerPasswords passwords,
        BattleReportCache reports, MapArtStore maps, GameFolderAccess folderAccess)
    {
        _folderAccess = folderAccess;
        _reports = reports;
        _maps = maps;
        _navigation = navigation;
        _mapCheck = mapCheck;
        _passwords = passwords;
        _tile = tile;
        _host = host;
        _ui = ui;
        _reporter = reporter;
        _settings = settings;
        _profiles = profiles;
        _library = library;
        _servers = servers;
        _dlcs = dlcs;
        _join = join;
        _move = move;
        _uninstall = uninstall;
        BackCommand = new Command(back);
        PlayCommand = new Command(() => UiTask.Run(IsPlaying ? CloseGameAsync() : PlayAsync(null)));
        UpdateCommand = new Command(() => QueueJob(JobKind.Update));
        RepairCommand = new Command(() => QueueJob(JobKind.Repair));
        MoveCommand = new Command(() => UiTask.Run(MoveAsync()));
        UninstallCommand = new Command(() => UiTask.Run(UninstallAsync()));
        OpenFolderCommand = new Command(() => { if (Install is { } i) AppUi.OpenFolder(i.InstallDir); });
        DesktopShortcutCommand = new Command(() => UiTask.Run(ToggleShortcutAsync(ShortcutPlace.Desktop)));
        MenuShortcutCommand = new Command(() => UiTask.Run(ToggleShortcutAsync(ShortcutPlace.Menu)));
        SteamShortcutCommand = new Command(() => UiTask.Run(ToggleSteamShortcutAsync()));
        InstallAllDlcCommand = new Command(() => QueueJob(JobKind.Dlc));
        host.DownloadChanged += OnDownloadChanged;
        host.DownloadRemoved += OnDownloadRemoved;
        tile.PropertyChanged += OnTileChanged;

        var s = settings.Load();
        if (Profile is { } p && Install is { } install)
        {
            var installed = GameLanguage.Installed(install.InstallDir);
            var offered = GameLanguage.Available(install.InstallDir);
            var downloading = host.Jobs.Where(j => IsOurLanguageJob(j) && j.State is JobState.Queued or JobState.Running or JobState.Paused)
                .Select(j => j.Filter).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var locale in (offered.Count > 0 ? offered : installed).OrderBy(LanguageName, StringComparer.OrdinalIgnoreCase))
                Languages.Add(new LanguageOption(locale, LanguageName(locale), installed.Contains(locale, StringComparer.OrdinalIgnoreCase), downloading.Contains(locale)));
            var current = s.LanguageFor(p, install.InstallDir);
            _language = Languages.FirstOrDefault(l => string.Equals(l.Locale, current, StringComparison.OrdinalIgnoreCase));
            _cloudSaves = !s.CloudSavesOff.Contains(p.Id, StringComparer.OrdinalIgnoreCase);
            IsSteamCopy = OperatingSystem.IsWindows() && System.IO.File.Exists(System.IO.Path.Combine(install.InstallDir, "steam_appid.txt"));
            _steamLaunchChoice = s.SteamLaunchGames.TryGetValue(p.Id, out var viaSteam) ? (viaSteam ? SteamThrough : SteamDirect) : SteamDefault;
        }
        CloudSavesAvailable = s.CloudSaves;
        BuildPlayOptions();
    }

    public string Name => _tile.Name;
    public GameProfile? Profile => _tile.Profile;
    public GameInstall? Install => _tile.Install;
    public bool IsInstalled => _tile.IsInstalled;
    public bool NotInstalled => !IsInstalled;
    public bool IsCatalog => _tile.IsCatalog;
    public bool ShowInstallIcon => NotInstalled && !IsCatalog;

    public bool Shows(GameTileViewModel tile) => ReferenceEquals(_tile, tile);

    private void OnTileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameTileViewModel.IsAdding)) PlayStateChanged();
    }
    public bool HasUpdate => _tile.HasUpdate;

    public Bitmap? KeyArt { get => _keyArt; private set => Set(ref _keyArt, value); }

    public bool IsEaPlay => _tile.IsEaPlay;
    public bool EaPlayEnded => _tile.EaPlayEnded;
    public bool UpdateUnfinished => Install?.UpdateUnfinished == true;
    public bool NeedsSetup => Install?.NeedsSetup == true;
    public bool StatusIsWarning => HasUpdate || EaPlayEnded || UpdateUnfinished || NeedsSetup;

    public string StatusText => IsCatalog ? "Add it to your EA account to install it." : IsPlayingVu ? VuStatus : EaPlayEnded ? EaPlayAccess.EndedReason : UpdateUnfinished ? "The last update didn't finish" : NeedsSetup ? "Not set up in its Wine prefix yet" : HasUpdate ? "Update available" : IsInstalled ? "" : "Not installed";

    public bool HasStatus => StatusText.Length > 0;

    public string PlayText => IsCatalog ? (_tile.IsAdding ? "Adding ..." : "Add to library") : IsPlaying ? (IsClosing ? "Stopping ..." : "Stop") : EaPlayEnded ? EaPlayAccess.EndedStatus : BlockingJob is { } job ? BlockedLabel(job) : UpdateUnfinished ? "Finish update" : NeedsSetup ? "Set up" : IsInstalled ? (OpensBattlelog ? "Battlelog" : "Play") : "Install";

    public bool OpensBattlelog => Profile is { } p && LaunchService.StartsThroughBattlelog(p.Id);
    public bool IsPlaying => Profile is { } p && (_host.Sessions.Any(r => r.Game.Id == p.Id) || IsPlayingVu);

    public bool IsPlayingVu => Profile is { Id: "bf3" } && _host.Sessions.Any(r => r.Game.Id == "vu") && _host.Sessions.All(r => r.Game.Id != "bf3");

    private string VuStatus => _host.Sessions.LastOrDefault(r => r.Game.Id == "vu")?.Server is { } server
        ? $"Playing Venice Unleashed on {server.ServerName ?? "a server"}" : "Playing Venice Unleashed";
    public bool CanPlay => IsCatalog ? !_tile.IsAdding : IsPlaying ? !IsClosing : !EaPlayEnded && Busy is null && BlockingJob is null or { State: JobState.Failed };
    public bool CanUsePlayOptions => !IsPlaying && !EaPlayEnded && Busy is null && BlockingJob is null && !UpdateUnfinished && !NeedsSetup;

    public bool ShowPlayIcon => IsInstalled && !IsPlaying && !UpdateUnfinished && !NeedsSetup;

    public Snow.App.DownloadJob? BlockingJob => Profile is { } p ? DownloadJobs.BlockingLaunch(_host.Jobs, p.Id, Install?.InstallDir) : null;

    public string? PlayBlockedTip => EaPlayEnded ? EaPlayAccess.EndedReason
        : BlockingJob is { State: JobState.Failed } failed ? (failed.Message is { Length: > 0 } why ? $"It failed: {why}" : "It failed.") + " Click to try again."
        : BlockingJob is { } job ? DownloadJobs.BlockedText(job, Name)
        : NeedsSetup ? "Its license, registry entry and PunkBuster are in another Wine prefix. Setting it up here takes a few minutes and may show installer windows." : null;

    private static string BlockedLabel(Snow.App.DownloadJob job) => job.State switch
    {
        JobState.Failed => job.Kind switch { JobKind.Install => "Retry install", JobKind.Update => "Retry update", JobKind.Setup => "Retry setup", _ => "Retry repair" },
        JobState.Paused => "Paused",
        _ => job.Kind switch { JobKind.Install => "Installing", JobKind.Update => "Updating", JobKind.Repair => "Repairing", JobKind.Setup => "Setting up", _ => "Downloading" },
    };

    private void PlayStateChanged()
    {
        OnPropertyChanged(nameof(PlayText));
        OnPropertyChanged(nameof(CanPlay)); OnPropertyChanged(nameof(CanUsePlayOptions));
        OnPropertyChanged(nameof(PlayBlockedTip));
    }

    public string? Busy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanPlay)); OnPropertyChanged(nameof(CanUsePlayOptions));
        }
    }

    public bool IsBusy => Busy is not null;

    public ObservableCollection<PlayOption> PlayOptions { get; } = new();
    public bool HasPlayOptions => PlayOptions.Count > 0 && !IsPlaying;

    public ObservableCollection<ServerRowViewModel> Servers { get; } = new();
    public bool HasServers => Servers.Count > 0;

    public bool HasServerBrowser => Profile is { } p && GameResolver.HasBattlelogJoin(p.Id);
    public bool HasBattleReports => Profile is { } p && Snow.Core.Battlelog.BattleReports.Games.Contains(p.Id);

    public ObservableCollection<DlcRow> Dlcs { get; } = new();
    public bool HasDlcs => Dlcs.Count > 0;
    public bool HasMainContent => HasServerBrowser || HasDlcs;
    public string DlcSummary => $"{Dlcs.Count(d => d.Installed)} of {Dlcs.Count} installed";
    public bool HasMissingDlcs => Dlcs.Any(d => !d.Installed && !d.InQueue);

    public ObservableCollection<LanguageOption> Languages { get; } = new();
    private string? _wantedLanguage;
    public bool HasLanguages => Languages.Count > 1;
    public bool HasGameSettings => IsInstalled && (HasLanguages || IsSteamCopy || CloudSavesAvailable);
    public string? InstallFolder => Install?.InstallDir;

    public LanguageOption? Language
    {
        get => _language;
        set
        {
            if (value is null || value == _language || Profile is null) return;
            if (value.Installed) UseLanguage(value);
            else if (value.Downloading) OnPropertyChanged(nameof(Language));
            else UiTask.Run(DownloadLanguageAsync(value));
        }
    }

    private void UseLanguage(LanguageOption language)
    {
        _language = language;
        OnPropertyChanged(nameof(Language));
        var id = Profile!.Id;
        _settings.Update(s => s with { GameLanguages = new(s.GameLanguages) { [id] = language.Locale } });
        UiTask.Run(AppHost.SettingsChangedAsync());
        _reporter.Info($"{Name} will run in {language.Label}.");
        UiTask.Run(SetInGameAsync(Profile!, language));
    }

    private async Task SetInGameAsync(GameProfile profile, LanguageOption language)
    {
        if (string.Equals(GameLanguage.Current(profile), language.Locale, StringComparison.OrdinalIgnoreCase)) return;
        if (!await Task.Run(() => GameLanguage.Set(profile, language.Locale)))
            _reporter.Warn($"Couldn't set {language.Label} in {Name}'s settings; Snow still starts it in {language.Label}.");
    }

    private async Task DownloadLanguageAsync(LanguageOption language)
    {
        OnPropertyChanged(nameof(Language));
        if (Profile is not { } p) return;
        if (await _ui.AskAsync($"Download {language.Label}?", $"{Name} has {language.Label} voice and text files that aren't on this PC yet. Snow downloads them, then the game runs in it.",
                new DialogChoice("Cancel"), new DialogChoice("Download", Primary: true)) != "Download") return;
        if (!_host.Queue(new Snow.App.DownloadJob { Kind = JobKind.Language, Game = p.Id, Label = $"{Name}: {language.Label}", Filter = language.Locale })) return;
        _wantedLanguage = language.Locale;
        ReplaceLanguage(language with { Downloading = true });
    }

    private void ReplaceLanguage(LanguageOption option)
    {
        var index = Languages.ToList().FindIndex(l => string.Equals(l.Locale, option.Locale, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) Languages[index] = option;
        OnPropertyChanged(nameof(Language));
    }

    private bool IsOurLanguageJob(Snow.App.DownloadJob job) =>
        job.Kind == JobKind.Language && Profile is { } p && string.Equals(job.Game, p.Id, StringComparison.OrdinalIgnoreCase);

    private void LanguageJobEnded(Snow.App.DownloadJob job)
    {
        if (Install is not { } install || job.Filter is not { } locale) return;
        var on = GameLanguage.Installed(install.InstallDir).Contains(locale, StringComparer.OrdinalIgnoreCase);
        if (Languages.FirstOrDefault(l => string.Equals(l.Locale, locale, StringComparison.OrdinalIgnoreCase)) is not { } option) return;
        var now = option with { Installed = on, Downloading = false };
        ReplaceLanguage(now);
        if (on && string.Equals(_wantedLanguage, locale, StringComparison.OrdinalIgnoreCase))
        {
            _wantedLanguage = null;
            UseLanguage(now);
        }
    }

    public bool CloudSavesAvailable { get; }

    private const string SteamDefault = "Default";
    private const string SteamThrough = "Through Steam";
    private const string SteamDirect = "Direct";

    public bool IsSteamCopy { get; private set; }

    public IReadOnlyList<string> SteamLaunchChoices { get; } = new[] { SteamDefault, SteamThrough, SteamDirect };

    private string _steamLaunchChoice = SteamDefault;

    public string SteamLaunchChoice
    {
        get => _steamLaunchChoice;
        set
        {
            if (!Set(ref _steamLaunchChoice, value) || Profile is not { } p) return;
            _settings.Update(s =>
            {
                var map = new Dictionary<string, bool>(s.SteamLaunchGames, StringComparer.OrdinalIgnoreCase);
                if (value == SteamThrough) map[p.Id] = true;
                else if (value == SteamDirect) map[p.Id] = false;
                else map.Remove(p.Id);
                return s with { SteamLaunchGames = map };
            });
            UiTask.Run(AppHost.SettingsChangedAsync());
        }
    }

    public WineSetupViewModel? Wine { get; init; }

    public bool HasWine => Wine is not null;

    public bool CloudSaves
    {
        get => _cloudSaves;
        set
        {
            if (!Set(ref _cloudSaves, value) || Profile is not { } p) return;
            _settings.Update(s =>
            {
                var off = s.CloudSavesOff.Where(id => !string.Equals(id, p.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (!value) off.Add(p.Id);
                return s with { CloudSavesOff = off };
            });
            UiTask.Run(AppHost.SettingsChangedAsync());
        }
    }

    public Command BackCommand { get; }
    public Command PlayCommand { get; }
    private bool _isClosing;
    public bool IsClosing { get => _isClosing; private set { if (Set(ref _isClosing, value)) { OnPropertyChanged(nameof(PlayText)); OnPropertyChanged(nameof(CanPlay)); OnPropertyChanged(nameof(CanUsePlayOptions)); } } }

    private async Task CloseGameAsync()
    {
        if (Install is not { } install || IsClosing) return;
        var vu = IsPlayingVu;
        var name = vu ? "Venice Unleashed" : Name;
        var dir = vu ? VeniceUnleashed.ClientDir : install.InstallDir;
        var ok = await _ui.AskAsync($"Stop {name}?", "Snow asks the game to quit, as if you closed its window. Anything you haven't saved is lost.",
            new DialogChoice("Cancel"), new DialogChoice("Stop", Danger: true));
        if (ok != "Stop") return;
        IsClosing = true;
        try
        {
            var result = await Task.Run(() => GameClosing.CloseAsync(dir, force: false));
            if (result != CloseResult.StillRunning) return;
            var force = await _ui.AskAsync($"{name} is still running", "It didn't quit when asked. Force it to close? Anything you haven't saved is lost.",
                new DialogChoice("Keep it running"), new DialogChoice("Force close", Danger: true));
            if (force != "Force close") return;
            if (await Task.Run(() => GameClosing.CloseAsync(dir, force: true)) == CloseResult.StillRunning)
                _reporter.Warn($"{name} could not be closed. Close it from the task manager.");
        }
        finally { IsClosing = false; }
    }
    public Command UpdateCommand { get; }
    public Command RepairCommand { get; }
    public Command MoveCommand { get; }
    public Command UninstallCommand { get; }
    public Command OpenFolderCommand { get; }

    public Command DesktopShortcutCommand { get; }

    public Command MenuShortcutCommand { get; }

    public Command SteamShortcutCommand { get; }

    public bool HasSteam => IsInstalled && GameShortcuts.SteamRoot() is not null;

    public string DesktopShortcutText => Profile is { } p && GameShortcuts.HasShortcut(p, ShortcutPlace.Desktop) ? "Remove desktop shortcut" : "Add desktop shortcut";

    private static string MenuName => OperatingSystem.IsWindows() ? "Start menu" : "app menu";

    public string MenuShortcutText => Profile is { } p && GameShortcuts.HasShortcut(p, ShortcutPlace.Menu) ? $"Remove from {MenuName}" : $"Add to {MenuName}";

    public string SteamShortcutText => Profile is { } p && GameShortcuts.InSteam(p) ? "Remove from Steam" : "Add to Steam";

    private async Task EnsureArtAsync(GameProfile profile)
    {
        if (GameShortcuts.ArtFile(profile, "cover.jpg") is not null || string.IsNullOrEmpty(profile.GameSlug)) return;
        await Task.Run(() => _library.SaveArtAsync(new ArtTarget(Name, profile.GameSlug), LibraryService.DefaultArtDirectory, NullReporter.Instance));
    }

    private async Task ToggleShortcutAsync(ShortcutPlace place)
    {
        if (Profile is not { } p) return;
        var where = place == ShortcutPlace.Desktop ? "desktop" : MenuName;
        if (GameShortcuts.HasShortcut(p, place))
        {
            GameShortcuts.RemoveShortcut(p, place);
            _reporter.Info($"Removed {Name} from your {where}.");
        }
        else
        {
            await EnsureArtAsync(p);
            if (GameShortcuts.AddShortcut(p, place, Install?.ExecutablePath) is { } problem) _reporter.Warn(problem);
            else _reporter.Info($"Added {Name} to your {where}.");
        }
        OnPropertyChanged(place == ShortcutPlace.Desktop ? nameof(DesktopShortcutText) : nameof(MenuShortcutText));
    }

    private async Task ToggleSteamShortcutAsync()
    {
        if (Profile is not { } p || GameShortcuts.SteamRoot() is not { } steam) return;
        var remove = GameShortcuts.InSteam(p);
        if (GameShortcuts.SteamRunning)
        {
            var answer = await _ui.AskAsync("Close Steam first?",
                "Steam rewrites its list of non-Steam games when it quits, so Snow can only change it while Steam is closed. " +
                "Snow can close Steam now; start it again afterwards.",
                new DialogChoice("Cancel"), new DialogChoice("Close Steam", Primary: true));
            if (answer != "Close Steam") return;
            if (!await GameShortcuts.CloseSteamAsync(steam)) { _reporter.Warn("Steam didn't close. Quit it yourself, then try again."); return; }
        }
        if (!remove) await EnsureArtAsync(p);
        var problem = remove ? GameShortcuts.RemoveFromSteam(p) : GameShortcuts.AddToSteam(p);
        if (problem is not null) _reporter.Warn(problem);
        else _reporter.Info(remove ? $"Removed {Name} from Steam." : $"Added {Name} to Steam. Start Steam to see it in your library.");
        OnPropertyChanged(nameof(SteamShortcutText));
    }
    public Command InstallAllDlcCommand { get; }

    public Task LoadAsync() => _loading ??= LoadOnceAsync();

    private async Task LoadOnceAsync()
    {
        var art = Path.Combine(LibraryService.DefaultArtDirectory, _tile.Slug, "keyart.jpg");
        if (File.Exists(art))
        {
            try { KeyArt = await Task.Run(() => Bitmap.DecodeToWidth(File.OpenRead(art), 1600)); }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { }
        }
        await Task.WhenAll(LoadServersAsync(), LoadDlcsAsync(), LoadBattlesAsync());
    }

    private const int RecentBattleCount = 5;

    private readonly BattleReportCache _reports;
    private readonly MapArtStore _maps;
    private int _battleCount;
    private bool _battlesLoaded;

    public ObservableCollection<ReportRowViewModel> RecentBattles { get; } = new();
    public bool HasRecentBattles => RecentBattles.Count > 0;
    public bool BattlesLoading => HasBattleReports && !_battlesLoaded;
    public bool NoBattles => _battlesLoaded && RecentBattles.Count == 0;
    public string AllBattlesText => _battleCount > RecentBattleCount ? $"All {_battleCount}" : "Show all";
    public Command ShowAllBattlesCommand => _showAllBattles ??= new(() => _navigation.ShowReports(Profile?.Id));
    private Command? _showAllBattles;

    private async Task LoadBattlesAsync()
    {
        if (!HasBattleReports || Profile is not { } p) return;
        try
        {
            var mine = (await _reports.ListAsync()).Where(r => r.Report.Game == p.Id).ToList();
            _battleCount = mine.Count;
            foreach (var report in mine.Take(RecentBattleCount))
                RecentBattles.Add(new ReportRowViewModel(report, _maps, _reports, row => _navigation.ShowReports(p.Id, row.Report)));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or IOException) { }
        _battlesLoaded = true;
        foreach (var n in new[] { nameof(HasRecentBattles), nameof(BattlesLoading), nameof(NoBattles), nameof(AllBattlesText) }) OnPropertyChanged(n);
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(IsPlayingVu));
        OnPropertyChanged(nameof(HasPlayOptions));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(PlayText));
        OnPropertyChanged(nameof(ShowPlayIcon));
        OnPropertyChanged(nameof(CanPlay)); OnPropertyChanged(nameof(CanUsePlayOptions));
    }

    private void BuildPlayOptions()
    {
        PlayOptions.Clear();
        if (Profile is not { } p || !IsInstalled) return;
        var profiles = _profiles.For(p.Id);
        if (profiles.Count > 0)
        {
            var chosen = _profiles.DefaultName(p.Id);
            PlayOptions.Add(new PlayOption("Default", "No extra arguments", chosen is null, new Command(() => UiTask.Run(PlayAsync("")))));
            foreach (var profile in profiles)
                PlayOptions.Add(new PlayOption(profile.Name, profile.Args.Length > 0 ? profile.Args : null,
                    string.Equals(profile.Name, chosen, StringComparison.OrdinalIgnoreCase), new Command(() => UiTask.Run(PlayAsync(profile.Name)))));
        }
        if (LaunchService.HasCampaign(p.Id))
            PlayOptions.Add(new PlayOption("Campaign", LaunchService.StartsThroughBattlelog(p.Id) ? "Start the single-player campaign" : "Start the campaign directly, without the game's own launcher",
                false, new Command(() => UiTask.Run(PlayCampaignAsync()))));
        if (GameResolver.HasBattlelogJoin(p.Id) && !LaunchService.StartsThroughBattlelog(p.Id))
            PlayOptions.Add(new PlayOption("Battlelog", "Open Battlelog signed in, then start the game from there", false,
                new Command(() => UiTask.Run(OpenBattlelogAsync(p.Id)))));
        if (p.Id == "bf3")
        {
            PlayOptions.Add(new PlayOption("Co-op", "A public co-op match: pick the mission and difficulty", false, new Command(() => UiTask.Run(PlayCoopAsync()))));
            PlayOptions.Add(VeniceUnleashed.IsInstalled
                ? new PlayOption("Venice Unleashed", "Battlefield 3 with mods and community servers", false, new Command(() => UiTask.Run(PlayVuAsync())))
                : new PlayOption("Install Venice Unleashed", "Free with Battlefield 3", false, new Command(() => UiTask.Run(InstallVuAsync()))));
        }
        OnPropertyChanged(nameof(HasPlayOptions));
    }

    private async Task PlayAsync(string? launchProfile)
    {
        if (IsCatalog) { _tile.AddCommand?.Execute(null); return; }
        if (EaPlayEnded) { _reporter.Warn($"{Name}: {EaPlayAccess.EndedReason}"); return; }
        if (BlockingJob is { State: JobState.Failed } failed)
        {
            _host.Host?.Downloads.Resume(failed.Id);
            Refresh();
            return;
        }
        if (!IsInstalled) { QueueJob(JobKind.Install); return; }
        if (UpdateUnfinished) { QueueJob(JobKind.Update); return; }
        if (NeedsSetup) { QueueJob(JobKind.Setup); return; }
        if (launchProfile is null && OpensBattlelog) { await OpenBattlelogAsync(Profile!.Id); return; }
        Busy = "Starting ...";
        try { await _host.LaunchAsync(Profile!, string.IsNullOrEmpty(launchProfile) ? null : launchProfile); }
        finally { Busy = null; Refresh(); }
    }

    private bool CanStart(string what)
    {
        if (Profile is null) return false;
        var reason = IsPlayingVu ? "Venice Unleashed is running. Close it first."
            : IsPlaying ? $"Snow sees {Name} running already. Close it first."
            : !CanPlay ? PlayBlockedTip ?? Busy ?? $"{Name} can't start right now." : null;
        if (reason is null) return true;
        _reporter.Warn($"{what}: {reason}");
        return false;
    }

    private async Task PlayCampaignAsync()
    {
        if (!CanStart("Campaign") || Profile is not { } p) return;
        Busy = "Starting the campaign ...";
        try { await _host.PlayCampaignAsync(p); }
        finally { Busy = null; Refresh(); }
    }

    private async Task PlayCoopAsync()
    {
        if (!CanStart("Co-op") || Profile is not { } p) return;
        if (await _ui.AskCoopAsync() is not { } choice) return;
        var mission = JoinService.CoopMissions.FirstOrDefault(m => m.Id == choice.Mission).Name ?? "Any mission";
        var difficulty = choice.Difficulty[..1] + choice.Difficulty[1..].ToLowerInvariant();
        Busy = "Starting co-op ...";
        try { await _join.RunCoopAsync(p, $"{mission} · {difficulty}", (say, _) => _host.PlayCoopAsync(p, choice.Mission, choice.Difficulty, say)); }
        finally { Busy = null; Refresh(); }
    }

    private async Task OpenBattlelogAsync(string section)
    {
        Busy = "Opening Battlelog ...";
        try
        {
            if (await Links.OpenBattlelogAsync(section) is { } problem) _reporter.Warn($"Battlelog: {problem}");
        }
        finally { Busy = null; }
    }

    private async Task PlayVuAsync()
    {
        Busy = "Starting Venice Unleashed ...";
        try { await _host.LaunchVuAsync(); }
        finally { Busy = null; }
    }

    private async Task InstallVuAsync()
    {
        Busy = "Installing Venice Unleashed ...";
        try { await _host.InstallVuAsync(); }
        finally { Busy = null; BuildPlayOptions(); }
    }

    private void QueueJob(JobKind kind) => UiTask.Run(QueueJobAsync(kind));

    private async Task QueueJobAsync(JobKind kind)
    {
        var game = Profile?.Id ?? _tile.Slug;
        if (!await _host.QueueForAsync(Profile, new Snow.App.DownloadJob { Kind = kind, Game = game, Label = Name }) && _host.Host is null)
            _reporter.Warn("Downloads run in the Snow started in a terminal (snow serve). Use: snow download " + game);
    }

    private async Task LoadServersAsync()
    {
        if (!HasServerBrowser || Profile is not { } p) return;
        var favorites = ServerBookmarks.Favorites.Where(s => s.Game == p.Id).ToList();
        var recent = ServerBookmarks.Recent.Where(s => s.Game == p.Id && favorites.All(f => f.Guid != s.Guid))
            .DistinctBy(s => s.Guid, StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        foreach (var (server, favorite) in favorites.Select(f => (f, true)).Concat(recent.Select(r => (r, false))))
            Servers.Add(new ServerRowViewModel(server, favorite, new Command(() => UiTask.Run(JoinAsync(server, Servers.FirstOrDefault(r => r.Guid == server.Guid)))),
                new Command(() => _navigation.ShowServer(server.Game, server.Guid))));
        OnPropertyChanged(nameof(HasServers));
        if (Servers.Count == 0) return;
        try
        {
            var list = await _servers.GetAsync(p.Id);
            foreach (var row in Servers)
                row.Live = list.Servers.FirstOrDefault(s => string.Equals(s.Guid, row.Guid, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException)
        {
            foreach (var row in Servers) row.Live = null;
        }
    }

    private MapDlcCheck? _mapCheck;
    private readonly ServerPasswords _passwords;
    private readonly AppNavigation _navigation;

    private async Task JoinAsync(ServerRef server, ServerRowViewModel? row)
    {
        if (row is { IsJoining: true }) return;
        if (row is not null) row.IsJoining = true;
        try
        {
            if (_mapCheck is not null && !await _mapCheck.ConfirmAsync(server.Game, server.Guid)) return;
            var (go, password) = await _passwords.AskAsync(server.Game, server.Guid, server.Name);
            if (!go) return;
            await _join.RunAsync("Getting ready to join", server.Name, (say, ct) => _host.JoinAsync(Profile, server.Game, server.Guid, cancellationToken: ct, reporter: say, password: password),
                window: server.Game != "vu");
        }
        finally { if (row is not null) row.IsJoining = false; }
        Refresh();
    }

    private async Task LoadDlcsAsync()
    {
        if (Profile is not { } p || Install is not { } install) return;
        if (await Task.Run(() => _dlcs.Kept(p, install.InstallDir)) is { } kept) ShowDlcs(kept);
        try { ShowDlcs(await _dlcs.AskAsync(p, install.InstallDir)); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException) { }
    }

    private void RecheckDlcs()
    {
        if (Install is not { } install) return;
        ShowDlcs(Dlcs.Select(r => r.Status.Refreshed(install.InstallDir)).ToList());
    }

    private void ShowDlcs(IReadOnlyList<DlcStatus> dlcs)
    {
        if (Profile is not { } p) return;
        {
            Dlcs.Clear();
            foreach (var d in dlcs)
            {
                var name = DlcName(d.Dlc.Name, Name);
                DlcRow? row = null;
                row = new DlcRow(d, name,
                    new Command(() => _host.Queue(new Snow.App.DownloadJob { Kind = JobKind.Dlc, Game = p.Id, Label = $"{Name}: {name}", Filter = d.Dlc.Name })),
                    new Command(() => UiTask.Run(UninstallDlcAsync(row!))));
                Dlcs.Add(row);
                UiTask.Run(LoadDlcPictureAsync(row));
            }
        }
        ApplyQueue();
    }

    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> _dlcPictures = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DlcPictureFiles = ["keyart-1x1.jpg", "cover.jpg", "keyart.jpg"];

    private static readonly HashSet<string> DlcArtAsked = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadDlcPictureAsync(DlcRow row)
    {
        if (row.Status.Dlc.GameSlug is not { Length: > 0 } slug) return;
        if (_dlcPictures.TryGetValue(slug, out var known)) { row.Picture = known; return; }
        var dir = Path.Combine(LibraryService.DefaultArtDirectory, slug);
        string? Existing() => DlcPictureFiles.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
        try
        {
            if (Existing() is null && DlcArtAsked.Add(slug))
                await Task.Run(() => _library.SaveArtAsync(new ArtTarget(row.Name, slug), LibraryService.DefaultArtDirectory, NullReporter.Instance));
            if (Existing() is not { } file) return;
            var picture = await Task.Run(() => { using var stream = File.OpenRead(file); return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 128); });
            _dlcPictures[slug] = picture;
            row.Picture = picture;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException
                                       or NotSignedInException or System.Text.Json.JsonException or ArgumentException) { }
    }

    private void ApplyQueue()
    {
        if (Profile is not { } p) return;
        var jobs = _host.Jobs.Where(j => j.Kind == JobKind.Dlc && string.Equals(j.Game, p.Id, StringComparison.OrdinalIgnoreCase) &&
                                         j.State is JobState.Queued or JobState.Running or JobState.Paused).ToList();
        foreach (var row in Dlcs)
            row.Job = jobs.LastOrDefault(j => j.Filter is { } f ? f == row.Status.Dlc.Name : !row.Installed);
        OnPropertyChanged(nameof(HasDlcs));
        OnPropertyChanged(nameof(HasMainContent));
        OnPropertyChanged(nameof(DlcSummary));
        OnPropertyChanged(nameof(HasMissingDlcs));
    }

    private bool IsOurDlcJob(Snow.App.DownloadJob job) =>
        job.Kind == JobKind.Dlc && Profile is { } p && string.Equals(job.Game, p.Id, StringComparison.OrdinalIgnoreCase);

    private void OnDownloadChanged(Snow.App.DownloadJob job)
    {
        if (IsOurDlcJob(job)) ApplyQueue();
        Avalonia.Threading.Dispatcher.UIThread.Post(PlayStateChanged);
    }

    private void OnDownloadRemoved(Snow.App.DownloadJob job)
    {
        if (IsOurLanguageJob(job)) Avalonia.Threading.Dispatcher.UIThread.Post(() => LanguageJobEnded(job));
        if (IsOurDlcJob(job)) RecheckDlcs();
        Avalonia.Threading.Dispatcher.UIThread.Post(PlayStateChanged);
    }

    private async Task UninstallDlcAsync(DlcRow row)
    {
        if (Install is not { } install || row.InQueue) return;
        var size = GameUninstall.DlcSize(row.Status);
        if (await _ui.AskAsync($"Uninstall {row.Name}?",
                row.Status.HasOldCopy
                    ? $"This deletes the old copy ({DiskSpace.Human(size)}). {Name} has newer files of this DLC itself, so you can still play it."
                    : $"This deletes its files ({DiskSpace.Human(size)}). {Name} and its other DLCs stay, and you can install it again any time.",
                new DialogChoice("Cancel"), new DialogChoice("Uninstall", Danger: true)) != "Uninstall") return;
        await Task.Run(() => GameUninstall.RemoveDlcAsync(install, row.Status, _folderAccess, _reporter));
        RecheckDlcs();
    }

    public void Detach()
    {
        _host.DownloadChanged -= OnDownloadChanged;
        _host.DownloadRemoved -= OnDownloadRemoved;
        _tile.PropertyChanged -= OnTileChanged;
    }

    public event Action<string?>? InstallChanged;

    private async Task MoveAsync()
    {
        if (Install is not { } install) return;
        var target = await _ui.PickFolderAsync($"Move {Name} to");
        if (target is null) return;
        var destination = GameMove.Destination(install, target);
        Busy = $"Moving to {ShortPath(destination)} ...";
        try
        {
            if (await _move.RunAsync(install, destination, _reporter)) _reporter.Info($"{Name} moved to {destination}.");
        }
        finally { Busy = null; InstallChanged?.Invoke(Profile?.Id); }
    }

    private async Task UninstallAsync()
    {
        if (Install is not { } install) return;
        var plan = _uninstall.Plan(install);
        var answer = await _ui.AskAsync($"Uninstall {Name}?",
            $"This deletes {ShortPath(plan.Dir)} ({DiskSpace.Human(plan.Bytes)}). Your saves stay, and you can install it again any time.",
            new DialogChoice("Cancel"), new DialogChoice("Uninstall", Danger: true));
        if (answer != "Uninstall") return;
        Busy = "Uninstalling ...";
        try
        {
            await _uninstall.RunAsync(plan, _reporter);
        }
        finally { Busy = null; InstallChanged?.Invoke(Profile?.Id); }
    }

    internal static string DlcName(string dlc, string game)
    {
        var name = LibraryViewModel.CleanName(dlc);
        if (name.StartsWith(game, StringComparison.OrdinalIgnoreCase) && name.Length > game.Length + 2)
            name = name[game.Length..].TrimStart(':', ' ', '-', '–');
        return name;
    }

    private static string LanguageName(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale.Replace('_', '-')).EnglishName; }
        catch (CultureNotFoundException) { return locale; }
    }

    private static string ShortPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !OperatingSystem.IsWindows() && path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}
