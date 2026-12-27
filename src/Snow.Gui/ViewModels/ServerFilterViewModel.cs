using System.Collections.ObjectModel;
using Snow.App;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class FilterChip(string key, string label, Action<FilterChip> toggle) : ObservableObject
{
    private bool _on;
    private string _label = label;

    public string Key => key;
    public string Label { get => _label; set => Set(ref _label, value); }
    public bool IsOn { get => _on; set => Set(ref _on, value); }
    public Command ToggleCommand => _toggle ??= new Command(() => toggle(this));
    private Command? _toggle;
}

public sealed class FilterChoice(string name, string anyText, string firstText, bool firstValue, string secondText, Action<bool?> choose) : ObservableObject
{
    private bool? _value;
    private bool _applies = true;

    public string Name => name;
    public string AnyText => anyText;
    public string FirstText => firstText;
    public string SecondText => secondText;
    public bool Applies { get => _applies; set => Set(ref _applies, value); }

    public bool IsAny { get => _value is null; set { if (value) choose(null); } }
    public bool IsFirst { get => _value == firstValue; set { if (value) choose(firstValue); } }
    public bool IsSecond { get => _value == !firstValue; set { if (value) choose(!firstValue); } }

    internal void Show(bool? value)
    {
        if (_value == value) return;
        _value = value;
        OnPropertyChanged(nameof(IsAny));
        OnPropertyChanged(nameof(IsFirst));
        OnPropertyChanged(nameof(IsSecond));
    }
}

public sealed class MapChoice(string key, string name, Action<MapChoice, bool> choose) : ObservableObject
{
    private bool _shown = true;

    public string Key => key;
    public string Name => name;

    public bool IsShown
    {
        get => _shown;
        set
        {
            if (_shown == value) return;
            _shown = value;
            OnPropertyChanged();
            choose(this, value);
        }
    }

    internal void Show(bool shown) => Set(ref _shown, shown, nameof(IsShown));
}

public sealed class MapGroup(string name, int? pack, Action<MapGroup, bool> chooseAll) : ObservableObject
{
    private string _summary = "";
    private string? _note;

    public string Name => name;
    public int? Pack => pack;
    public ObservableCollection<MapChoice> Maps { get; } = new();
    public Command AllCommand => _all ??= new Command(() => chooseAll(this, true));
    public Command NoneCommand => _none ??= new Command(() => chooseAll(this, false));
    private Command? _all;
    private Command? _none;

    public string Summary { get => _summary; set { if (Set(ref _summary, value)) OnPropertyChanged(nameof(IsOpen)); } }

    private bool? _open;

    public bool IsOpen => _open ?? Summary != "All";

    public Command ToggleCommand => _toggle ??= new Command(() =>
    {
        _open = !IsOpen;
        OnPropertyChanged(nameof(IsOpen));
    });
    private Command? _toggle;
    public string? Note { get => _note; set { if (Set(ref _note, value)) OnPropertyChanged(nameof(HasNote)); } }
    public bool HasNote => Note is not null;
}

public sealed class ServerFilterViewModel : ObservableObject, IDisposable
{
    private static readonly string[] BattlelogGames = ["bf3", "bf4", "bfh"];
    private static readonly int[] KnownTickRates = [30, 60, 120, 144];
    private static readonly string[] KnownPresets = ["Normal", "Hardcore", "Infantry only", "Custom"];

    private readonly ISettingsStore _settings;
    private readonly MapDlcCheck _mapCheck;
    private readonly Avalonia.Threading.DispatcherTimer _save;
    private string? _game;
    private ServerListFilter _filter = new();
    private IReadOnlySet<int>? _ownedPacks;
    private bool _checkingPacks;
    private int _packCheck;
    private IReadOnlyList<GameServer> _servers = Array.Empty<GameServer>();
    private string _matchText = "";

    public ServerFilterViewModel(ISettingsStore settings, MapDlcCheck mapCheck)
    {
        _settings = settings;
        _mapCheck = mapCheck;
        _save = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _save.Tick += (_, _) => Save();
        Ranked = new FilterChoice("Ranked", "Any", "Ranked", true, "Unranked", v => Change(f => f with { Ranked = v }));
        Password = new FilterChoice("Password", "Any", "Hide", false, "Only", v => Change(f => f with { Password = v }));
        PunkBuster = new FilterChoice("PunkBuster", "Any", "On", true, "Off", v => Change(f => f with { PunkBuster = v }));
        FairFight = new FilterChoice("FairFight", "Any", "On", true, "Off", v => Change(f => f with { FairFight = v }));
        SettingChoices = [Ranked, PunkBuster, FairFight];
        MinPlayerChips = Singles([(0, "Any"), (1, "1+"), (8, "8+"), (16, "16+"), (32, "32+")], v => f => f with { MinPlayers = v });
        MinFreeChips = Singles([(0, "Any"), (1, "1+"), (2, "2+"), (4, "4+"), (8, "8+")], v => f => f with { MinFree = v });
        PingChips = Singles([(0, "Any"), (50, "50 ms"), (100, "100 ms"), (150, "150 ms")],
            v => f => f with { MaxPing = v == 0 ? null : v });
        SizeChips =
        [
            Chip(nameof(ServerSize.UpTo16), "16 or less", _ => Toggle(_filter.Sizes, ServerSize.UpTo16, l => f => f with { Sizes = l })),
            Chip(nameof(ServerSize.UpTo32), "24 to 32", _ => Toggle(_filter.Sizes, ServerSize.UpTo32, l => f => f with { Sizes = l })),
            Chip(nameof(ServerSize.UpTo48), "48", _ => Toggle(_filter.Sizes, ServerSize.UpTo48, l => f => f with { Sizes = l })),
            Chip(nameof(ServerSize.Over48), "64 or more", _ => Toggle(_filter.Sizes, ServerSize.Over48, l => f => f with { Sizes = l })),
        ];
        ResetCommand = new Command(() => Change(f => new ServerListFilter { Sort = f.Sort }));
    }

    public event Action? Changed;

    public ServerListFilter Filter => _filter;

    public bool Matches(GameServer server) => ServerListFilter.Matches(server, _filter, _filter.OwnedMapsOnly ? _ownedPacks : null);

    public ObservableCollection<FilterChip> ModeChips { get; } = new();
    public ObservableCollection<MapGroup> MapGroups { get; } = new();
    public IReadOnlyList<FilterChip> MinPlayerChips { get; }
    public ObservableCollection<FilterChip> SortChips { get; } = new();
    public IReadOnlyList<FilterChip> MinFreeChips { get; }
    public IReadOnlyList<FilterChip> SizeChips { get; }
    public ObservableCollection<FilterChip> RegionChips { get; } = new();
    public IReadOnlyList<FilterChip> PingChips { get; }
    public ObservableCollection<FilterChip> TickRateChips { get; } = new();
    public ObservableCollection<FilterChip> PresetChips { get; } = new();
    public FilterChoice Ranked { get; }
    public FilterChoice Password { get; }
    public FilterChoice PunkBuster { get; }
    public FilterChoice FairFight { get; }
    public IReadOnlyList<FilterChoice> SettingChoices { get; }
    public Command ResetCommand { get; }

    public bool HasModes => ModeChips.Count > 0;
    public bool HasMaps => MapGroups.Count > 0;
    public bool HasRegions => RegionChips.Count > 0;
    public bool HasPing => _game is null || !ServerBrowser.IsGatewayGame(_game);
    public bool HasBots => _game == "vu";
    public bool HasRegionsAndPing => HasRegions && HasPing;
    public bool HasLocation => HasRegions || HasPing;
    public bool HasTickRates => TickRateChips.Count > 0;
    public bool HasPresets => PresetChips.Count > 0;

    public bool HideEmpty { get => _filter.HideEmpty; set => Change(f => f with { HideEmpty = value }); }
    public bool HideFull { get => _filter.HideFull; set => Change(f => f with { HideFull = value }); }
    public bool IgnoresBots { get => !_filter.CountBots; set => Change(f => f with { CountBots = !value }); }
    public bool FriendsOnly { get => _filter.FriendsOnly; set => Change(f => f with { FriendsOnly = value }); }

    public bool OwnedMapsOnly
    {
        get => _filter.OwnedMapsOnly;
        set
        {
            Change(f => f with { OwnedMapsOnly = value });
            if (value) CheckOwnedPacks();
        }
    }

    public string OwnedMapsHint =>
        _ownedPacks is not null ? "Maps from DLCs you don't have installed are hidden. Base game maps always show."
        : _checkingPacks ? "Checking your DLCs ... every map shows until then."
        : "Snow couldn't tell which DLCs you have, so every map shows.";

    public int Count => _filter.Count;
    public bool HasFilters => Count > 0;
    public string ButtonText => Count > 0 ? $"Filters · {Count}" : "Filters";
    public string MatchText { get => _matchText; private set => Set(ref _matchText, value); }

    public void ShowCounts(int matching, int total) =>
        MatchText = total == 1 ? $"{matching} of 1 server matches" : $"{matching} of {total:N0} servers match";

    public void ShowGame(string game)
    {
        if (game == _game) return;
        if (_save.IsEnabled) Save();
        _game = game;
        _filter = Load(game);
        _ownedPacks = null;
        _packCheck++;
        _checkingPacks = false;
        _servers = Array.Empty<GameServer>();
        ModeChips.Clear();
        MapGroups.Clear();
        RegionChips.Clear();
        TickRateChips.Clear();
        PresetChips.Clear();
        SortChips.Clear();
        foreach (var n in new[] { nameof(HasPing), nameof(HasBots), nameof(HasRegionsAndPing), nameof(HasLocation) }) OnPropertyChanged(n);
        var sorts = new List<(int, string)> { ((int)ServerSort.Players, "Players"), ((int)ServerSort.Name, "Name"), ((int)ServerSort.Map, "Map") };
        if (!ServerBrowser.IsGatewayGame(game)) sorts.Add(((int)ServerSort.Ping, "Ping"));
        foreach (var chip in Singles(sorts, v => f => f with { Sort = (ServerSort)v })) SortChips.Add(chip);
        Sync();
        if (_filter.OwnedMapsOnly) CheckOwnedPacks();
        Changed?.Invoke();
    }

    public void ShowServers(IReadOnlyList<GameServer> servers)
    {
        _servers = servers;
        SyncChoices();
    }

    public void CheckOwnedPacks()
    {
        if (_game is not { } game) return;
        var check = ++_packCheck;
        _checkingPacks = true;
        OnPropertyChanged(nameof(OwnedMapsHint));
        UiTask.Run(CheckOwnedPacksAsync(game, check));
    }

    private async Task CheckOwnedPacksAsync(string game, int check)
    {
        IReadOnlySet<int>? owned;
        try { owned = await _mapCheck.OwnedPacksAsync(game, askEa: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or OperationCanceledException) { owned = null; }
        if (check != _packCheck) return;
        _checkingPacks = false;
        var changed = !SamePacks(_ownedPacks, owned);
        _ownedPacks = owned;
        OnPropertyChanged(nameof(OwnedMapsHint));
        SyncMapNotes();
        if (changed && _filter.OwnedMapsOnly) Changed?.Invoke();
    }

    private static bool SamePacks(IReadOnlySet<int>? a, IReadOnlySet<int>? b) =>
        a is null ? b is null : b is not null && a.SetEquals(b);

    private ServerListFilter Load(string game)
    {
        var settings = _settings.Load();
        if (settings.ServerFilters.TryGetValue(game, out var kept)) return kept;
        if (settings.ServerFilterForAllGames is not { } shared) return new ServerListFilter();
        var moved = shared.ForGame(game);
        _settings.Update(s => s.ServerFilters.ContainsKey(game) ? s : s with
        {
            ServerFilterForAllGames = null,
            ServerFilters = new Dictionary<string, ServerListFilter>(s.ServerFilters) { [game] = moved },
        });
        return moved;
    }

    private void Save()
    {
        _save.Stop();
        if (_game is not { } game) return;
        var settings = _settings.Load();
        if (settings.ServerFilters.TryGetValue(game, out var kept) && kept == _filter) return;
        var filter = _filter;
        _settings.Update(s => s with { ServerFilters = new Dictionary<string, ServerListFilter>(s.ServerFilters) { [game] = filter } });
    }

    private void Change(Func<ServerListFilter, ServerListFilter> change)
    {
        var changed = change(_filter);
        if (changed == _filter) return;
        _filter = changed;
        _save.Stop();
        _save.Start();
        Sync();
        Changed?.Invoke();
    }

    private void Sync()
    {
        foreach (var n in new[] { nameof(HideEmpty), nameof(HideFull), nameof(IgnoresBots), nameof(FriendsOnly), nameof(OwnedMapsOnly), nameof(Count), nameof(HasFilters), nameof(ButtonText) })
            OnPropertyChanged(n);
        Ranked.Show(_filter.Ranked);
        Password.Show(_filter.Password);
        PunkBuster.Show(_filter.PunkBuster);
        FairFight.Show(_filter.FairFight);
        foreach (var chip in MinPlayerChips) chip.IsOn = chip.Key == $"{_filter.MinPlayers}";
        foreach (var chip in SortChips) chip.IsOn = chip.Key == $"{(int)_filter.Sort}";
        foreach (var chip in MinFreeChips) chip.IsOn = chip.Key == $"{_filter.MinFree}";
        foreach (var chip in PingChips) chip.IsOn = chip.Key == $"{_filter.MaxPing ?? 0}";
        foreach (var chip in SizeChips) chip.IsOn = _filter.Sizes.Any(s => s.ToString() == chip.Key);
        SyncChoices();
    }

    private void SyncChoices()
    {
        if (_game is not { } game) return;
        var battlelog = BattlelogGames.Contains(game);

        SyncChips(ModeChips, Distinct(_servers.Select(s => s.ModeLabel).Concat(_filter.Modes)), _filter.Modes,
            key => _ => Toggle(_filter.Modes, key, l => f => f with { Modes = l }));
        SyncChips(RegionChips, Distinct(_servers.Select(s => s.Region is { } r ? ServerBrowser.RegionLabel(r) : null).Concat(_filter.Regions)), _filter.Regions,
            key => _ => Toggle(_filter.Regions, key, l => f => f with { Regions = l }));
        var tickRates = (game == "bf4" ? KnownTickRates : [])
            .Concat(_servers.Select(s => s.TickRate).OfType<int>()).Concat(_filter.TickRates).Distinct().Order().Select(t => $"{t}").ToList();
        SyncChips(TickRateChips, tickRates, _filter.TickRates.Select(t => $"{t}").ToList(),
            key => _ => Toggle(_filter.TickRates, int.Parse(key, CultureInfo.InvariantCulture), l => f => f with { TickRates = l }), key => $"{key} Hz");
        var presets = (battlelog ? KnownPresets : []).Concat(Distinct(_servers.Select(s => s.Preset).Concat(_filter.Presets)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SyncChips(PresetChips, presets, _filter.Presets, key => _ => Toggle(_filter.Presets, key, l => f => f with { Presets = l }));

        Ranked.Applies = battlelog || _filter.Ranked is not null || _servers.Any(s => s.Ranked is not null);
        PunkBuster.Applies = battlelog || _filter.PunkBuster is not null || _servers.Any(s => s.PunkBuster is not null);
        FairFight.Applies = battlelog || _filter.FairFight is not null || _servers.Any(s => s.FairFight is not null);

        SyncMaps(game);
        foreach (var n in new[] { nameof(HasModes), nameof(HasRegions), nameof(HasRegionsAndPing), nameof(HasLocation), nameof(HasTickRates), nameof(HasPresets), nameof(HasMaps) })
            OnPropertyChanged(n);
    }

    private void SyncMaps(string game)
    {
        var maps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, name) in MapNames.Known(game)) maps.TryAdd(code, name);
        foreach (var s in _servers)
            if (ServerListFilter.MapKey(s) is { Length: > 0 } key) maps.TryAdd(key, s.MapLabel ?? MapNames.Of(game, s.Map) ?? key);
        foreach (var hidden in _filter.HiddenMaps) maps.TryAdd(hidden, MapNames.Of(game, hidden) ?? hidden);

        var groups = maps.GroupBy(m => MapNames.PackOf(m.Key)).OrderBy(g => g.Key ?? -1).ToList();
        var wanted = groups.Select(g => GroupName(game, g.Key)).ToList();
        for (var i = MapGroups.Count - 1; i >= 0; i--)
            if (!wanted.Contains(MapGroups[i].Name)) MapGroups.RemoveAt(i);
        var hiddenMaps = _filter.HiddenMaps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < groups.Count; i++)
        {
            var name = wanted[i];
            if (i >= MapGroups.Count || MapGroups[i].Name != name)
                MapGroups.Insert(i, new MapGroup(name, groups[i].Key, ChooseGroup));
            var group = MapGroups[i];
            var entries = groups[i].OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase).ToList();
            for (var j = group.Maps.Count - 1; j >= 0; j--)
                if (!entries.Any(e => string.Equals(e.Key, group.Maps[j].Key, StringComparison.OrdinalIgnoreCase))) group.Maps.RemoveAt(j);
            for (var j = 0; j < entries.Count; j++)
                if (j >= group.Maps.Count || !string.Equals(group.Maps[j].Key, entries[j].Key, StringComparison.OrdinalIgnoreCase))
                    group.Maps.Insert(j, new MapChoice(entries[j].Key, entries[j].Value, ChooseMap));
            foreach (var map in group.Maps) map.Show(!hiddenMaps.Contains(map.Key));
            var shown = group.Maps.Count(m => m.IsShown);
            group.Summary = shown == group.Maps.Count ? "All" : shown == 0 ? "None" : $"{shown} of {group.Maps.Count}";
        }
        SyncMapNotes();
    }

    private void SyncMapNotes()
    {
        foreach (var group in MapGroups)
            group.Note = group.Pack is { } pack && _ownedPacks is { } owned && !owned.Contains(pack) ? "Not installed" : null;
    }

    private static string GroupName(string game, int? pack) => pack is { } p ? MapNames.PackName(game, p) : "Base game";

    private void ChooseMap(MapChoice map, bool shown) =>
        Change(f => f with { HiddenMaps = With(f.HiddenMaps, [map.Key], hide: !shown) });

    private void ChooseGroup(MapGroup group, bool shown) =>
        Change(f => f with { HiddenMaps = With(f.HiddenMaps, group.Maps.Select(m => m.Key).ToList(), hide: !shown) });

    private static List<string> With(IReadOnlyList<string> hidden, IReadOnlyList<string> keys, bool hide)
    {
        var result = hidden.Where(h => !keys.Contains(h, StringComparer.OrdinalIgnoreCase)).ToList();
        if (hide) result.AddRange(keys);
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private void Toggle<T>(IReadOnlyList<T> chosen, T value, Func<IReadOnlyList<T>, Func<ServerListFilter, ServerListFilter>> with)
    {
        var same = typeof(T) == typeof(string) ? (IEqualityComparer<T>)StringComparer.OrdinalIgnoreCase : EqualityComparer<T>.Default;
        var list = chosen.Contains(value, same) ? chosen.Where(v => !same.Equals(v, value)).ToList() : chosen.Append(value).Order().ToList();
        Change(with(list));
    }

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.OfType<string>().Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static void SyncChips(ObservableCollection<FilterChip> shown, List<string> wanted, IReadOnlyList<string> on,
        Func<string, Action<FilterChip>> toggle, Func<string, string>? label = null)
    {
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!wanted.Contains(shown[i].Key, StringComparer.OrdinalIgnoreCase)) shown.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
            if (i >= shown.Count || !string.Equals(shown[i].Key, wanted[i], StringComparison.OrdinalIgnoreCase))
                shown.Insert(i, Chip(wanted[i], label?.Invoke(wanted[i]) ?? wanted[i], toggle(wanted[i])));
        foreach (var chip in shown) chip.IsOn = on.Contains(chip.Key, StringComparer.OrdinalIgnoreCase);
    }

    private static FilterChip Chip(string key, string label, Action<FilterChip> toggle) => new(key, label, toggle);

    private List<FilterChip> Singles(IReadOnlyList<(int Value, string Label)> choices, Func<int, Func<ServerListFilter, ServerListFilter>> with) =>
        choices.Select(c => Chip($"{c.Value}", c.Label, _ => Change(with(c.Value)))).ToList();

    public void Dispose()
    {
        if (_save.IsEnabled) Save();
        _save.Stop();
    }
}
