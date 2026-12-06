using System.Collections.ObjectModel;
using Snow.Core.Platform;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class WineSetupViewModel : ObservableObject
{
    private readonly WineSetup _setup;
    private readonly AppUi _ui;
    private readonly GuiReporter _reporter;
    private readonly string? _gameId;
    private readonly PrefixSwitchQuestion? _question;
    private IReadOnlyList<ProtonBuild> _builds = [];
    private bool _filling;

    public WineSetupViewModel(WineSetup setup, AppUi ui, GuiReporter reporter, string? gameId = null, PrefixSwitchQuestion? question = null)
    {
        _setup = setup;
        _question = question;
        _ui = ui;
        _reporter = reporter;
        _gameId = gameId;
        ChangePrefixCommand = new Command(() => UiTask.Run(ChangePrefixAsync()));
        DefaultPrefixCommand = new Command(() => Save(c => c with { Prefix = "" }, o => o with { Prefix = null }));
        ChooseProtonCommand = new Command(() => UiTask.Run(ChooseProtonAsync()));
        ChooseWineCommand = new Command(() => UiTask.Run(ChooseWineAsync()));
        UseGeneralCommand = new Command(() => UsesGeneralSetup = true);
        ResetPrefixCommand = new Command(() => { if (_question is { } q) UiTask.Run(q.ResetAsync(_setup, _gameId)); });
        Rescan();
    }

    public bool IsGame => _gameId is not null;

    private WineGameOverride? Own => _gameId is { } id ? _setup.OverrideFor(id) : null;

    private WineConfig Shown => _setup.AsSaved(_gameId);

    private WineConfig General => _setup.AsSaved();

    private bool? _askedOwn;

    public bool OwnSetup { get => _askedOwn ?? (IsGame && Own is not null); set { if (value) SetOwn(true); } }

    public bool UsesGeneralSetup { get => !OwnSetup; set { if (value) SetOwn(false); } }

    private void SetOwn(bool own)
    {
        if (_gameId is not { } id || own == OwnSetup || _askedOwn is not null) return;
        _askedOwn = own;
        OnPropertyChanged(nameof(OwnSetup));
        OnPropertyChanged(nameof(UsesGeneralSetup));
        var runner = Shown.Runner;
        var confirm = own
            ? new SwitchQuestion("Give this game its own setup?", "It keeps running the way it does now. Then you can change its runner, prefix and Proton here.")
            : new SwitchQuestion("Use the general setup?", $"This game runs with the general setup ({GeneralText}) from its next start.");
        UiTask.Run(ChangeAsync(s => own ? s.ChangeGame(id, o => o with { Runner = o.Runner ?? runner }) : s.UseGeneral(id), confirm));
    }

    public Command UseGeneralCommand { get; }

    public Command ResetPrefixCommand { get; }

    public string EffectiveText
    {
        get
        {
            var effective = _setup.Effective(_gameId);
            var parts = new List<string> { RunnerName(effective.Runner), ShortPath(effective.Prefix) };
            if (effective.Runner != WineRunner.Wine) parts.Add(effective.Proton is { } proton ? FolderName(proton) : effective.Runner == WineRunner.Umu ? "newest GE-Proton" : "no Proton folder set");
            else if (!string.IsNullOrWhiteSpace(effective.Wine)) parts.Add(effective.Wine);
            return string.Join(" · ", parts);
        }
    }

    private WineRunner? _askedRunner;

    public WineRunner Runner => _askedRunner ?? Shown.Runner;

    public bool RunnerWine { get => Runner == WineRunner.Wine; set { if (value) SetRunner(WineRunner.Wine); } }
    public bool RunnerProton { get => Runner == WineRunner.Proton; set { if (value) SetRunner(WineRunner.Proton); } }
    public bool RunnerUmu { get => Runner == WineRunner.Umu; set { if (value) SetRunner(WineRunner.Umu); } }

    public bool ProtonAvailable => Runner == WineRunner.Proton;

    private void SetRunner(WineRunner runner)
    {
        if (runner == Runner || _askedRunner is not null) return;
        _askedRunner = runner;
        OnPropertyChanged(nameof(RunnerWine));
        OnPropertyChanged(nameof(RunnerProton));
        OnPropertyChanged(nameof(RunnerUmu));
        var who = IsGame ? "This game runs" : "Games on the general setup run";
        var name = runner == WineRunner.Wine && string.IsNullOrWhiteSpace(Shown.Wine) ? "System Wine" : RunnerName(runner);
        Save(c => c with { Runner = runner }, o => o with { Runner = runner },
            new SwitchQuestion($"Switch to {name}?", $"{who} with {name} from the next start."));
    }

    public string RunnerHint => RunnerHintFor(Runner);

    private Version? SystemWineVersion => Runner == WineRunner.Wine && !OperatingSystem.IsWindows()
        ? Snow.Core.Platform.WineVersion.Of(string.IsNullOrWhiteSpace(Shown.Wine) ? "wine" : Shown.Wine)
        : null;

    public string? WineVersionText => Runner != WineRunner.Wine ? null
        : SystemWineVersion is { } version ? $"Uses Wine {version}." : "Wine wasn't found: install it, or choose umu.";

    public string? WineVersionWarning => Snow.Core.Platform.WineVersion.OlderNote(SystemWineVersion);

    public static string RunnerHintFor(WineRunner runner) => runner switch
    {
        WineRunner.Umu => "umu-launcher with GE-Proton, the way Lutris and Heroic run games. Snow downloads both itself; nothing to install.",
        WineRunner.Proton => "Runs a Proton folder without Steam's runtime, so some parts of games, such as the PunkBuster service, fail. umu runs the same Proton inside the runtime: pick it under umu.",
        _ => "Your system's Wine, or one you choose. For people who keep their own Wine; Snow adds DXVK to the prefix.",
    };

    public string? RunnerEnvironmentNote => Ignored(_setup.EnvironmentOverrides.Runner, Own?.Runner);

    public string Prefix => ShortPath(Shown.Prefix);

    public bool PrefixMissing => !File.Exists(Path.Combine(Shown.Prefix, "system.reg"));

    public bool PrefixIsChosen => IsGame ? Own?.Prefix is not null : !string.IsNullOrWhiteSpace(_setup.Saved.Prefix);

    public string PrefixHint
    {
        get
        {
            var what = PrefixIsChosen ? "Chosen folder"
                : IsGame && Runner == General.Runner ? "Same as the general setup"
                : $"Default for {RunnerName(Runner)}";
            return PrefixMissing ? $"{what} · doesn't exist yet: created on first download or start" : what;
        }
    }

    public string? PrefixEnvironmentNote => Ignored(_setup.EnvironmentOverrides.Prefix, Own?.Prefix);

    public Command ChangePrefixCommand { get; }
    public Command DefaultPrefixCommand { get; }

    private async Task ChangePrefixAsync()
    {
        if (await _ui.PickFolderAsync("Wine prefix") is { } dir)
            Save(c => c with { Prefix = dir }, o => o with { Prefix = dir });
    }

    public bool ShowProton => Runner != WineRunner.Wine;

    public ObservableCollection<Choice> ProtonChoices { get; } = new();

    private string? ProtonValue => IsGame ? Expand(Own?.Proton) : _setup.Saved.Proton is { Length: > 0 } p ? WineConfig.ExpandHome(p) : null;

    private Choice? _protonAsked;

    public Choice? Proton
    {
        get => _protonAsked ?? ProtonChoices.FirstOrDefault(c => c.Value == ProtonValue);
        set
        {
            if (_filling || value is null || value.Value == ProtonValue || _protonAsked is not null) return;
            _protonAsked = value;
            OnPropertyChanged();
            SwitchProton(value.Value);
        }
    }

    public string? ProtonProblem => Runner == WineRunner.Proton && string.IsNullOrEmpty(Shown.Proton)
        ? "The Proton runner needs a Proton folder: pick one, or choose umu." : null;

    public string? ProtonEnvironmentNote => Ignored(_setup.EnvironmentOverrides.Proton, Own?.Proton);

    public Command ChooseProtonCommand { get; }

    private async Task ChooseProtonAsync()
    {
        if (await _ui.PickFolderAsync("Proton folder") is not { } dir) return;
        if (!ProtonBuilds.IsProton(dir))
        {
            _reporter.Warn($"{FolderName(dir)} has no proton script: pick the folder of a Proton build, like GE-Proton.");
            return;
        }
        SwitchProton(dir);
    }

    private void SwitchProton(string? proton)
    {
        var who = IsGame ? "This game runs" : "Every game on the general setup runs";
        Save(c => c with { Proton = proton }, o => o with { Proton = proton }, new SwitchQuestion("Change the Proton version?",
            $"{who} with {ProtonName(proton)} from its next start; a running game keeps its current Proton until it's restarted. " +
            "The games stay set up: Proton keeps the prefix's registry, license and PunkBuster."));
    }

    private string GeneralText
    {
        get
        {
            var general = _setup.Effective(null);
            return general.Runner == WineRunner.Wine ? RunnerName(general.Runner)
                : $"{RunnerName(general.Runner)}, {(general.Proton is { } p ? FolderName(p) : "newest GE-Proton")}";
        }
    }

    private string ProtonName(string? proton) => proton switch
    {
        { } chosen => FolderName(chosen),
        null when IsGame => $"the general setup's Proton ({(General.Proton is { } p ? FolderName(p) : "umu's default")})",
        null when Runner == WineRunner.Umu => "umu's default (the newest GE-Proton)",
        null => "no Proton folder",
    };

    public bool ShowWine => Runner == WineRunner.Wine;

    public ObservableCollection<Choice> WineChoices { get; } = new();

    private string? WineValue => IsGame ? Own?.Wine : _setup.Saved.Wine is { Length: > 0 } w ? w : null;

    public Choice? WineBinary
    {
        get => WineChoices.FirstOrDefault(c => c.Value == WineValue);
        set
        {
            if (_filling || value is null || value.Value == WineValue) return;
            Save(c => c with { Wine = value.Value }, o => o with { Wine = value.Value });
        }
    }

    public string? WineEnvironmentNote => Ignored(_setup.EnvironmentOverrides.Wine, Own?.Wine);

    public Command ChooseWineCommand { get; }

    private async Task ChooseWineAsync()
    {
        if (await _ui.PickFileAsync("Wine program") is { } file)
            Save(c => c with { Wine = file }, o => o with { Wine = file });
    }

    public void Rescan()
    {
        _builds = ProtonBuilds.Find();
        Refresh();
    }

    private void Save(Func<WineConfig, WineConfig> general, Func<WineGameOverride, WineGameOverride> game, SwitchQuestion? confirm = null)
    {
        var own = OwnSetup;
        UiTask.Run(ChangeAsync(s => _gameId is { } id ? own && s.ChangeGame(id, game) : s.ChangeGeneral(general), confirm));
    }

    private async Task ChangeAsync(Func<WineSetup, bool> change, SwitchQuestion? confirm = null)
    {
        var changed = _question is not null ? await _question.ChangeAsync(_setup, change, confirm)
            : (confirm is null || await _ui.AskAsync(confirm.Title, confirm.Text, new DialogChoice("Cancel"), new DialogChoice(SwitchQuestion.Switch, Primary: true)) == SwitchQuestion.Switch)
              && change(_setup);
        if (changed) Saved();
        else Refresh();
    }

    private void Saved()
    {
        Snow.Core.Platform.Wine.Reload();
        UiTask.Run(AppHost.SettingsChangedAsync());
        Refresh();
    }

    private void Refresh()
    {
        _protonAsked = null;
        _askedRunner = null;
        _askedOwn = null;
        Fill(ProtonChoices, ProtonOptions());
        Fill(WineChoices, WineOptions());
        OnPropertyChanged(string.Empty);
    }

    private void Fill(ObservableCollection<Choice> target, IReadOnlyList<Choice> wanted)
    {
        if (target.SequenceEqual(wanted)) return;
        _filling = true;
        try
        {
            target.Clear();
            foreach (var choice in wanted) target.Add(choice);
        }
        finally { _filling = false; }
    }

    private List<Choice> ProtonOptions() => ProtonOptions(General, Runner, _builds, IsGame, ProtonValue);

    public static List<Choice> ProtonOptions(WineConfig general, WineRunner runner, IReadOnlyList<ProtonBuild> builds, bool forGame, string? chosen)
    {
        var options = new List<Choice>();
        if (forGame)
        {
            var name = general.Proton is { } p ? FolderName(p) : general.Runner == WineRunner.Umu || runner == WineRunner.Umu ? "umu's default" : "none";
            options.Add(new Choice(null, $"Same as the general setup ({name})"));
        }
        else options.Add(new Choice(null, runner == WineRunner.Umu ? "umu's default (newest GE-Proton)" : "Not set"));
        options.AddRange(builds.Select(b => new Choice(b.Path, b.Name)));
        if (chosen is { } value && options.All(o => o.Value != value)) options.Add(new Choice(value, FolderName(value)));
        return options;
    }

    private List<Choice> WineOptions()
    {
        var options = new List<Choice>();
        if (IsGame)
        {
            options.Add(new Choice(null, $"Same as the general setup ({(string.IsNullOrWhiteSpace(General.Wine) ? "system wine" : General.Wine)})"));
            options.Add(new Choice("", "System wine"));
        }
        else options.Add(new Choice(null, "System wine"));
        if (WineValue is { Length: > 0 } chosen) options.Add(new Choice(chosen, chosen));
        return options;
    }

    private string? Ignored(string? variable, object? ownValue) =>
        variable is not null && (!IsGame || ownValue is null) ? $"{variable} is set, so this is ignored." : null;

    private static string? Expand(string? path) => path is { Length: > 0 } p ? WineConfig.ExpandHome(p) : null;

    public static string RunnerName(WineRunner runner) => runner switch
    {
        WineRunner.Umu => "umu",
        WineRunner.Proton => "Proton",
        _ => "Wine",
    };

    public static string FolderName(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

    public static string ShortPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}
