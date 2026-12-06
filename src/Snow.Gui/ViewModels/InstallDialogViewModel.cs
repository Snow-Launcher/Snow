using System.Collections.ObjectModel;
using Snow.App;
using Snow.Core.Game;
using Snow.Core.Platform;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public enum PrefixMode { Shared, Own, Custom }

public sealed class InstallDialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<bool> _answer = new();
    private readonly AppUi _ui;
    private readonly WineSetup? _wine;
    private readonly string _gameId;
    private readonly string _folderName;
    private readonly string _defaultFolder;
    private readonly string? _copy;
    private readonly IReadOnlyList<ProtonBuild> _builds = [];
    private readonly (WineRunner Runner, string? Prefix, string? Proton) _start;
    private string _folder;
    private bool _remember;
    private bool _advancedOpen;
    private WineRunner _runner;
    private PrefixMode _mode;
    private string? _customPrefix;
    private string? _proton;
    private IReadOnlyList<string> _dlcs = [];
    private bool _withDlcs = true;
    private bool _filling;

    public InstallDialogViewModel(string name, string gameId, string defaultFolder, AppUi ui, WineSetup? wine, string? copy = null)
    {
        Name = name;
        _gameId = gameId;
        _defaultFolder = Path.TrimEndingDirectorySeparator(defaultFolder);
        _copy = copy is null ? null : Path.TrimEndingDirectorySeparator(copy);
        _folder = _copy ?? _defaultFolder;
        _folderName = Path.GetFileName(_defaultFolder);
        UseCopyCommand = new Command(() => { if (_copy is not null) { _folder = _copy; OnPropertyChanged(string.Empty); } });
        _ui = ui;
        _wine = wine;
        ChangeFolderCommand = new Command(() => UiTask.Run(ChangeFolderAsync()));
        ChangePrefixCommand = new Command(() => UiTask.Run(PickPrefixAsync(_mode)));
        ToggleAdvancedCommand = new Command(() => AdvancedOpen = !AdvancedOpen);
        InstallCommand = new Command(Install);
        CancelCommand = new Command(() => _answer.TrySetResult(false));
        if (wine is null) return;

        _builds = ProtonBuilds.Find();
        var own = wine.OverrideFor(gameId);
        _runner = wine.AsSaved(gameId).Runner;
        _proton = Expand(own?.Proton);
        var ownPrefix = Expand(own?.Prefix);
        _mode = ownPrefix is null ? PrefixMode.Shared : SamePath(ownPrefix, GamePrefix) ? PrefixMode.Own : PrefixMode.Custom;
        _customPrefix = _mode == PrefixMode.Custom ? ownPrefix : null;
        _start = (_runner, ownPrefix, _proton);
        FillProton();
    }

    public string Name { get; }
    public string Title => $"Install {Name}";

    public string Folder => _folder;
    public string FolderText => WineSetupViewModel.ShortPath(_folder);
    public bool FolderChanged => !SamePath(_folder, _defaultFolder);

    public bool UsesCopy => _copy is not null && SamePath(_folder, _copy);
    private bool ContinuesDownload => !UsesCopy && InstalledBuild.Unfinished(_folder) == Work.Install;

    public string FolderNote => UsesCopy
        ? $"{Name} is already in this folder. Snow checks its files, downloads only what's missing or broken, and sets it up."
        : ContinuesDownload ? "A download here didn't finish. Snow continues it and keeps the files that are already there." : "";
    public bool HasFolderNote => FolderNote.Length > 0;
    public string InstallText => UsesCopy ? "Use this copy" : ContinuesDownload ? "Continue download" : "Install";

    public bool CanUseCopy => _copy is not null && !UsesCopy;
    public string UseCopyText => _copy is null ? "" : $"Use the copy in {WineSetupViewModel.ShortPath(_copy)}";
    public Command UseCopyCommand { get; }

    public string SpaceText => DiskSpace.FreeSpace(_folder) is long free ? $"{DiskSpace.Human(free)} free on this drive" : "";

    public Command ChangeFolderCommand { get; }

    private async Task ChangeFolderAsync()
    {
        if (await _ui.PickFolderAsync($"Install {Name} in") is not { } picked) return;
        picked = Path.TrimEndingDirectorySeparator(picked);
        _folder = string.Equals(Path.GetFileName(picked), _folderName, StringComparison.OrdinalIgnoreCase) ? picked : Path.Combine(picked, _folderName);
        OnPropertyChanged(string.Empty);
    }

    public string Parent => Path.GetDirectoryName(_folder) ?? _folder;
    public bool CanRemember => !UsesCopy && !SamePath(Parent, Path.GetDirectoryName(_defaultFolder) ?? _defaultFolder);
    public bool Remember { get => _remember; set => Set(ref _remember, value); }
    public bool RememberParent => CanRemember && Remember;

    public bool HasDlcs => _dlcs.Count > 0;
    public string DlcText => $"Also download its {(_dlcs.Count == 1 ? "DLC" : $"{_dlcs.Count} DLCs")}";
    public string DlcList => string.Join("\n", _dlcs.Take(12)) + (_dlcs.Count > 12 ? $"\nand {_dlcs.Count - 12} more" : "");
    public bool WithDlcs { get => _withDlcs; set => Set(ref _withDlcs, value); }
    public bool AddDlcs => HasDlcs && WithDlcs;

    public void ShowDlcs(IReadOnlyList<string> names)
    {
        _dlcs = names;
        OnPropertyChanged(nameof(HasDlcs));
        OnPropertyChanged(nameof(DlcText));
        OnPropertyChanged(nameof(DlcList));
    }

    public bool ShowAdvanced => _wine is not null;
    public bool AdvancedOpen { get => _advancedOpen; set { if (Set(ref _advancedOpen, value)) OnPropertyChanged(nameof(AdvancedArrow)); } }
    public string AdvancedArrow => AdvancedOpen ? "▾" : "▸";
    public Command ToggleAdvancedCommand { get; }

    public string AdvancedSummary => _wine is null ? "" : string.Join(" · ", RunnerName, WineSetupViewModel.ShortPath(PrefixPath ?? "no folder chosen"));

    private string RunnerName => WineSetupViewModel.RunnerName(_runner);

    public bool RunnerWine { get => _runner == WineRunner.Wine; set { if (value) SetRunner(WineRunner.Wine); } }
    public bool RunnerProton { get => _runner == WineRunner.Proton; set { if (value) SetRunner(WineRunner.Proton); } }
    public bool RunnerUmu { get => _runner == WineRunner.Umu; set { if (value) SetRunner(WineRunner.Umu); } }
    public bool ProtonAvailable => _start.Runner == WineRunner.Proton;
    public string RunnerHint => WineSetupViewModel.RunnerHintFor(_runner);

    private void SetRunner(WineRunner runner)
    {
        if (runner == _runner) return;
        _runner = runner;
        FillProton();
        OnPropertyChanged(string.Empty);
    }

    public bool ShowProton => _runner != WineRunner.Wine;
    public ObservableCollection<Choice> ProtonChoices { get; } = new();

    public Choice? Proton
    {
        get => ProtonChoices.FirstOrDefault(c => c.Value == _proton);
        set
        {
            if (_filling || value is null || value.Value == _proton) return;
            _proton = value.Value;
            OnPropertyChanged(nameof(ProtonProblem));
        }
    }

    public string? ProtonProblem => _runner == WineRunner.Proton && _proton is null && _wine?.AsSaved().Proton is null
        ? "The Proton runner needs a Proton folder: pick one, or choose umu." : null;

    private void FillProton()
    {
        if (_wine is null) return;
        var wanted = WineSetupViewModel.ProtonOptions(_wine.AsSaved(), _runner, _builds, forGame: true, _proton);
        _filling = true;
        try
        {
            ProtonChoices.Clear();
            foreach (var choice in wanted) ProtonChoices.Add(choice);
        }
        finally { _filling = false; }
    }

    public bool PrefixShared { get => _mode == PrefixMode.Shared; set { if (value) SetMode(PrefixMode.Shared); } }
    public bool PrefixOwn { get => _mode == PrefixMode.Own; set { if (value) SetMode(PrefixMode.Own); } }
    public bool PrefixCustom { get => _mode == PrefixMode.Custom; set { if (value) SetMode(PrefixMode.Custom); } }

    private void SetMode(PrefixMode mode)
    {
        if (mode == _mode) return;
        if (mode == PrefixMode.Custom && _customPrefix is null) { UiTask.Run(PickPrefixAsync(_mode)); return; }
        _mode = mode;
        OnPropertyChanged(string.Empty);
    }

    private async Task PickPrefixAsync(PrefixMode before)
    {
        if (await _ui.PickFolderAsync("Wine prefix") is { } dir)
        {
            _customPrefix = Path.TrimEndingDirectorySeparator(dir);
            _mode = PrefixMode.Custom;
        }
        else _mode = before;
        OnPropertyChanged(string.Empty);
    }

    public Command ChangePrefixCommand { get; }

    private string GamePrefix => GamesLayout.Current.GamePrefix(_gameId);

    private string? ChosenPrefix => _mode switch
    {
        PrefixMode.Own => GamePrefix,
        PrefixMode.Custom => _customPrefix,
        _ => null,
    };

    private string? PrefixPath => ChosenPrefix ?? SharedPrefix;

    private string? SharedPrefix => _wine?.AsSaved() is { } general
        ? general.Runner == _runner ? general.Prefix : WineConfig.DefaultPrefix(_runner)
        : null;

    public string PrefixText => PrefixPath is { } path ? WineSetupViewModel.ShortPath(path) : "";

    public string PrefixHint => _mode switch
    {
        PrefixMode.Own => "A prefix only this game uses. Takes more space, keeps it apart from other games.",
        PrefixMode.Custom => "A Wine prefix you chose.",
        _ => $"The prefix your other {RunnerName} games use.",
    };

    public Command InstallCommand { get; }
    public Command CancelCommand { get; }
    public Task<bool> Answer => _answer.Task;

    private void Install()
    {
        if (_wine is not null && (_runner, ChosenPrefix, _proton) != _start
            && _wine.SetGame(_gameId, _runner, ChosenPrefix, _proton))
        {
            Snow.Core.Platform.Wine.Reload();
            UiTask.Run(AppHost.SettingsChangedAsync());
        }
        _answer.TrySetResult(true);
    }

    private static string? Expand(string? path) => path is { Length: > 0 } p ? Path.TrimEndingDirectorySeparator(WineConfig.ExpandHome(p)) : null;

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
