using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Snow.App;
using Snow.Core.Battlelog;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record ReportDay(string Label);

public sealed record ReportGameChip(string? Game, string Label, bool IsOn, Command Pick);

public sealed record ReportRangeChip(string Label, bool IsOn, Command Pick);

public sealed record SummaryStat(string Value, string Label, string? Tip = null);


public sealed class ReportRowViewModel : ObservableObject
{
    private static readonly string[] AvatarColors = { "#3A5A86", "#7A4E2E", "#4E6B3A", "#6B3A6B", "#2E6B6B", "#86503A" };
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private readonly BattleReportCache _cache;
    private Bitmap? _map;
    private BattleReportStats? _stats;
    private BattleReportDetails _details = BattleReportDetails.None;
    private bool _statsLoaded;
    private bool _statsFailed;
    private bool _isSelected;

    public AvatarView? Avatar { get; init; }

    public ReportRowViewModel(AccountBattleReport report, MapArtStore maps, BattleReportCache cache, Action<ReportRowViewModel> select)
    {
        Report = report;
        _cache = cache;
        Select = new Command(() => select(this));
        OpenOnBattlelog = new Command(() => Links.Open(report.PageUrl));
        UiTask.Run(LoadMapAsync(maps));
    }

    public AccountBattleReport Report { get; }
    public Command Select { get; }
    public Command OpenOnBattlelog { get; }

    public string MapLabel => Report.MapLabel;
    public string GameLabel => GameName(Report.Report.Game);
    public string Server => Report.Report.Server;
    public string Subtitle => Join(GameLabel, Report.ModeLabel, Server);
    public string ShortSubtitle => Join(TimeText, Report.ModeLabel);
    public string DetailSubtitle => Join(Report.ModeLabel, Server);
    public string Soldier => Report.AccountName;
    public string Initial => Soldier.Length > 0 ? Soldier[..1].ToUpperInvariant() : "?";
    public string AvatarColor => AvatarColors[(int)((uint)Soldier.Aggregate(17, (h, c) => h * 31 + c) % AvatarColors.Length)];
    public DateTime PlayedAt => Report.Report.PlayedAt.LocalDateTime;
    public string TimeText => PlayedAt.ToString("HH:mm", English);
    public string WhenText => DayLabel(PlayedAt) + " " + TimeText;
    public string Who => Join(Soldier, GameLabel, WhenText);

    public BattleResult Result => _stats is { Result: not BattleResult.Unknown } s ? s.Result : Report.Report.Result;
    public string ResultText => Result switch { BattleResult.Won => "Won", BattleResult.Lost => "Lost", BattleResult.LeftEarly => "Left", _ => "–" };
    public bool IsWon => Result == BattleResult.Won;
    public bool IsLost => Result == BattleResult.Lost;
    public bool IsLeft => Result == BattleResult.LeftEarly;
    public bool IsUnknown => Result == BattleResult.Unknown;

    public Bitmap? Map { get => _map; private set => Set(ref _map, value); }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    public bool HasStats => _stats is not null;
    public bool StatsLoading => !_statsLoaded;
    public bool NoStats => _statsLoaded && _stats is null;
    public bool Expired => _details.Expired;

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(14);
    public bool LikelyExpired => Expired || (!_statsLoaded || _statsFailed) && DateTimeOffset.Now - Report.Report.PlayedAt > KeptFor;
    public string? RowTip => LikelyExpired ? "Battlelog keeps battle reports for about two weeks; this one is probably gone." : null;
    public bool CanOpenOnBattlelog => !Expired;
    public string NoStatsText => _statsFailed ? "Battlelog's details couldn't be read right now."
        : Expired ? "Battlelog no longer keeps this battle's report: only its line in the list is left."
        : HasScoreboard ? "You're not on this battle's scoreboard: Battlelog didn't record your part in it."
        : "Battlelog has no details for this battle.";
    public bool HasScoreboard => _details.Teams.Any(t => t.Players.Count > 0);
    public BattleReportDetails Details => _details;
    public string Kills => _stats?.Kills.ToString(English) ?? "";
    public string Deaths => _stats?.Deaths.ToString(English) ?? "";
    public string KillsDeaths => _stats is { } s ? $"{s.Kills} / {s.Deaths}" : "";
    public string Ratio => _stats is { } s ? (s.Kills / (double)Math.Max(1, s.Deaths)).ToString("0.00", English) : "";
    public string Score => _stats?.Score.ToString("N0", English) ?? "";
    public string Players => _stats is { Players: > 0 } s ? $"{s.Players} players in this round" : "";

    public PlayerRoundStats? Round => _details.Round;
    public bool HasRound => Round is not null;
    public string Assists => Count(Round?.KillAssists);
    public string Accuracy => Percent(Round?.Accuracy, "0.0%");
    public string BestStreak => Count(Round?.BestStreak);
    public string Headshots => Round?.HeadshotsAtLeast is { } h ? "≥ " + h.ToString(English) : "–";
    public string HeadshotShare => Round?.HeadshotsPerKillAtLeast is { } share ? "≥ " + share.ToString("0%", English) : "–";
    public string HeadshotTip => HeadshotEstimate(Round);
    public string TopWeapon => Round?.TopWeapon is { } w ? w.Kills is { } k ? $"{w.Name} · {k}" : w.Name : "–";
    public string? TopWeaponTip => Round?.TopWeapon is { Kills: { } k } w ? $"{w.Name}: {k} kills this round" : null;

    public static string HeadshotEstimate(PlayerRoundStats? round) => round switch
    {
        null => "Headshots aren't in Battlelog's reports.",
        { HeadshotRibbons: null } => "Headshots aren't in Battlelog's reports, and this round's own report isn't saved, so they can't be estimated.",
        { HeadshotRibbons: { } n, HeadshotsPerRibbon: var per } =>
            $"Estimated from headshot ribbons: each {RibbonName(round.Game)} is {per} headshots. "
            + $"{n} this round, so at least {n * per} and at most {n * per + per - 1}.",
    };

    public static string RibbonName(string game) => game switch { "bf3" => "Accuracy Ribbon", _ => "Headshot Ribbon" };

    private static string Count(int? value) => value?.ToString(English) ?? "–";

    private static string Percent(double? value, string format) => value?.ToString(format, English) ?? "–";

    public async Task LoadStatsAsync()
    {
        if (_statsLoaded && !_statsFailed) return;
        _statsLoaded = false;
        _statsFailed = false;
        OnPropertyChanged(string.Empty);
        try
        {
            _details = await _cache.DetailsAsync(Report);
            _stats = _details.Me;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            _statsFailed = true;
        }
        _statsLoaded = true;
        OnPropertyChanged(string.Empty);
    }

    private async Task LoadMapAsync(MapArtStore maps) => Map = await maps.GetAsync(Report.Report.Game, Report.Report.Map);

    public static string GameName(string game) => game switch { "bf3" => "BF3", "bf4" => "BF4", _ => game };

    public static string DayLabel(DateTime local)
    {
        var days = (DateTime.Today - local.Date).Days;
        return days switch
        {
            0 => "Today",
            1 => "Yesterday",
            < 7 when days > 0 => local.ToString("dddd", English),
            _ when local.Year == DateTime.Today.Year => local.ToString("ddd d MMM", English),
            _ => local.ToString("ddd d MMM yyyy", English),
        };
    }

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}

public sealed class ReportsViewModel : ObservableObject
{
    private const string AllSoldiers = "All soldiers";

    private readonly BattleReportCache _cache;
    private readonly MapArtStore _maps;
    private readonly PlayerRequests _requests;
    private readonly PlayerBlocking _blocking;
    private readonly AppUi _ui;
    private readonly RankIconStore _ranks;
    private List<ReportRowViewModel> _rows = [];
    private string? _game;
    private string _soldier = AllSoldiers;
    private ReportRowViewModel? _selected;
    private bool _loading;
    private bool _loaded;
    private AccountBattleReport? _wantReport;

    public ReportsViewModel(BattleReportCache cache, MapArtStore maps, PlayerRequests requests, PlayerBlocking blocking, AppUi ui, RankIconStore ranks)
    {
        _cache = cache;
        _maps = maps;
        _requests = requests;
        _blocking = blocking;
        _ui = ui;
        _ranks = ranks;
        requests.Changed += BuildScoreboard;
        RefreshCommand = new Command(() => UiTask.Run(LoadAsync(refresh: true)));
        ShowRanges();
    }

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly (int Count, string Label)[] RangeChoices = [(10, "Last 10"), (25, "Last 25"), (0, "All")];

    private readonly ConcurrentDictionary<string, PlayerRoundStats> _rounds = new(StringComparer.Ordinal);
    private List<ReportRowViewModel> _shown = [];
    private int _range = 10;
    private int _summaryVersion;
    private IReadOnlyList<SummaryStat> _summaryStats = [];
    private string _summaryTitle = "";
    private string _summaryFrom = "";
    private string _summaryNote = "";

    public ObservableCollection<ReportRangeChip> Ranges { get; } = new();

    public IReadOnlyList<SummaryStat> SummaryStats
    {
        get => _summaryStats;
        private set { if (Set(ref _summaryStats, value)) OnPropertyChanged(nameof(HasSummaryStats)); }
    }

    public bool HasSummaryStats => SummaryStats.Count > 0;
    public bool HasSummary => _shown.Count > 0;
    public string SummaryTitle { get => _summaryTitle; private set => Set(ref _summaryTitle, value); }
    public string SummaryFrom { get => _summaryFrom; private set => Set(ref _summaryFrom, value); }
    public string SummaryNote { get => _summaryNote; private set { if (Set(ref _summaryNote, value)) OnPropertyChanged(nameof(HasSummaryNote)); } }
    public bool HasSummaryNote => SummaryNote.Length > 0;

    private void ShowRanges()
    {
        Ranges.Clear();
        foreach (var (count, label) in RangeChoices)
            Ranges.Add(new ReportRangeChip(label, _range == count, new Command(() => { _range = count; ShowRanges(); UiTask.Run(UpdateSummaryAsync()); })));
    }

    private async Task UpdateSummaryAsync()
    {
        var version = ++_summaryVersion;
        OnPropertyChanged(nameof(HasSummary));
        var rows = (_range > 0 ? _shown.Take(_range) : _shown).ToList();
        foreach (var row in rows)
            if (row.Round is { HasPlayerReport: true } known) _rounds[RoundKey(row.Report)] = known;
        var reports = rows.Select(r => r.Report).ToList();
        var rounds = await Task.Run(() => reports.Select(r => _rounds.TryGetValue(RoundKey(r), out var known) ? known : Archived(r)).ToList());
        if (version != _summaryVersion) return;
        var averages = RoundAverages.Of(rounds);
        SummaryTitle = rows.Count == 1 ? "1 game" : _range > 0 && _shown.Count > _range ? $"Last {rows.Count} games" : $"All {rows.Count} games";
        SummaryFrom = averages.Counted > 0 && averages.Counted < averages.Games ? $"  ·  stats from {averages.Counted} of {averages.Games} games" : "";
        SummaryNote = averages.Counted == 0 ? "No stats saved for these games yet. Snow saves each battle's report as it reads it from Battlelog." : "";
        SummaryStats = averages.Counted == 0 ? [] : SummaryOf(averages, rows, rounds);
    }

    private PlayerRoundStats? Archived(AccountBattleReport report)
    {
        var round = BattleReportService.ArchivedRound(report);
        if (round is { HasPlayerReport: true }) _rounds[RoundKey(report)] = round;
        return round;
    }

    private static List<SummaryStat> SummaryOf(RoundAverages a, List<ReportRowViewModel> rows, List<PlayerRoundStats?> rounds)
    {
        var stats = new List<SummaryStat>
        {
            new(Format(a.WinRate, "0%"), "Win rate", $"{a.Wins} won of {a.Decided} games with a known result"),
            new(Format(a.KillsPerGame, "0.0"), "Kills / game", $"{a.Kills.ToString("N0", English)} kills in {a.Counted} games"),
            new(Format(a.DeathsPerGame, "0.0"), "Deaths / game", $"{a.Deaths.ToString("N0", English)} deaths in {a.Counted} games"),
            new(Format(a.KillDeathRatio, "0.00"), "K/D", "All kills divided by all deaths"),
            new(Format(a.Accuracy, "0.0%"), "Accuracy", a.ShotsFired > 0
                ? $"{a.ShotsHit.ToString("N0", English)} hits from {a.ShotsFired.ToString("N0", English)} shots"
                : "The average of each game's accuracy"),
            new(Format(a.ScorePerGame, "N0"), "Score / game"),
            new(a.HeadshotsPerKillAtLeast is { } share ? "≥ " + share.ToString("0%", English) : "–", "HS/K ≈", a.RoundsWithRibbons > 0
                ? $"Estimated from headshot ribbons in {a.RoundsWithRibbons} games: at least {a.HeadshotsAtLeast} headshots for {a.KillsWithRibbons.ToString("N0", English)} kills. Each ribbon counts as the fewest headshots it takes, so the real share is higher."
                : "Needs each game's own report, which Snow saves as it reads battles from Battlelog."),
        };
        if (a.BestIndex is { } best && rounds[best] is { Kills: { } kills })
            stats.Add(new SummaryStat($"{kills} kills", "Best round", $"{rows[best].MapLabel} · {rows[best].WhenText}"));
        return stats;
    }

    private static string Format(double? value, string format) => value?.ToString(format, English) ?? "–";

    private static string RoundKey(AccountBattleReport r) => r.Report.Game + "/" + r.Report.ReportId + "/" + r.Report.PersonaId;

    public ObservableCollection<object> Items { get; } = new();
    public ObservableCollection<ReportGameChip> Games { get; } = new();
    public ObservableCollection<string> Soldiers { get; } = new();

    public Command RefreshCommand { get; }

    public int SoldierIndex
    {
        get => Soldiers.IndexOf(_soldier);
        set
        {
            if (value < 0 || value >= Soldiers.Count || Soldiers[value] == _soldier) return;
            _soldier = Soldiers[value];
            OnPropertyChanged();
            Show();
        }
    }

    public bool HasSoldiers => Soldiers.Count > 2;

    public ReportRowViewModel? Selected
    {
        get => _selected;
        private set
        {
            if (_selected == value) return;
            if (_selected is not null) { _selected.IsSelected = false; _selected.PropertyChanged -= OnSelectedChanged; }
            _selected = value;
            ScoreboardOpen = false;
            if (value is not null) { value.IsSelected = true; value.PropertyChanged += OnSelectedChanged; UiTask.Run(value.LoadStatsAsync()); }
            BuildScoreboard();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
        }
    }

    public bool HasSelected => Selected is not null;

    private IReadOnlyList<TeamView> _scoreboard = [];

    public IReadOnlyList<TeamView> Scoreboard { get => _scoreboard; private set => Set(ref _scoreboard, value); }

    private void OnSelectedChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not ("" or null or nameof(ReportRowViewModel.Details))) return;
        BuildScoreboard();
        if (sender is ReportRowViewModel { Round.HasPlayerReport: true } row && !_rounds.ContainsKey(RoundKey(row.Report))) UiTask.Run(UpdateSummaryAsync());
    }

    private void BuildScoreboard()
    {
        if (Selected is not { } row) { Scoreboard = []; return; }
        var game = row.Report.Report.Game;
        var mine = _rows.Select(r => r.Report.Report.PersonaId).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        Scoreboard = row.Details.Teams.Select(t => new TeamView(t.Name, t.Players.Select((p, i) => PlayerOf(game, row, p, i + 1, mine)).ToList(), null) { Won = t.Won })
            .ToList();
    }

    private PlayerRow PlayerOf(string game, ReportRowViewModel row, ScoreboardPlayer p, int place, HashSet<string> mine)
    {
        var profile = ServerBrowser.ProfileUrl(game, p.Name);
        var you = p.PersonaId == row.Report.Report.PersonaId;
        return new PlayerRow(place, p.Name, Snow.Content.Servers.SquadNames.Of(p.Squad) ?? "",
            p.Score, p.Kills, p.Deaths, "", _requests.IsFriend(p.Name), new Command(() => Links.Open(profile)), new Command(() => { }), profile is not null)
        {
            Joinable = false,
            LeftEarly = p.LeftEarly,
            AddFriend = new Command(() => UiTask.Run(_requests.AddFriendAsync(p.Name))),
            Message = new Command(() => UiTask.Run(_requests.OpenChatAsync(p.Name, _requests.AvatarFor(game, p.Name, null, null)))),
            OpenEaProfile = new Command(() => _requests.OpenPlayer(p.Name)),
            CopyName = new Command(() => UiTask.Run(_ui.CopyAsync(p.Name))),
            Block = new Command(() => UiTask.Run(_blocking.BlockAsync(p.Name))),
            ClanTag = p.ClanTag,
            IsPending = _requests.IsPending(p.Name),
            WithdrawRequest = new Command(() => UiTask.Run(_requests.WithdrawAsync(p.Name))),
            Avatar = _requests.AvatarFor(game, p.Name, null, null),
            IsYou = you,
            IsYourAccount = !you && mine.Contains(p.PersonaId),
            RankIcon = p.Rank > 0 ? _ranks.Get(game, p.Rank) : null,
        };
    }

    private bool _scoreboardOpen;

    public bool ScoreboardOpen { get => _scoreboardOpen; set => Set(ref _scoreboardOpen, value); }

    public Command ShowScoreboardCommand => _showScoreboard ??= new(() => ScoreboardOpen = Selected?.HasScoreboard == true);
    public Command CloseScoreboardCommand => _closeScoreboard ??= new(() => ScoreboardOpen = false);
    private Command? _showScoreboard;
    private Command? _closeScoreboard;

    public bool IsLoading { get => _loading; private set { if (Set(ref _loading, value)) { OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(ShowsLoading)); OnPropertyChanged(nameof(RefreshLabel)); } } }

    public bool ShowsLoading => IsLoading && Items.Count == 0;

    public string RefreshLabel => IsLoading && Items.Count > 0 ? "Refreshing ..." : "Refresh";

    public bool IsEmpty => !IsLoading && _loaded && Items.Count == 0;

    public string EmptyText => _rows.Count == 0
        ? "No battle reports yet. Battlelog keeps the reports of your Battlefield 3 and 4 rounds; they show up here a few minutes after a round ends."
        : "No battles for this filter.";

    public void ShowGame(string? game, AccountBattleReport? report = null)
    {
        _wantReport = report;
        _game = game;
        _soldier = AllSoldiers;
        OnPropertyChanged(nameof(SoldierIndex));
        if (_loaded) Show();
    }

    public async Task LoadAsync(bool refresh = false)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            if (_rows.Count == 0 && !_cache.HasList && await BattleReportCache.SavedAsync() is { Count: > 0 } saved)
            {
                Take(saved);
                _loaded = true;
                IsLoading = false;
                Refresh();
            }
            Take(await _cache.ListAsync(refresh));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or IOException or Snow.Content.Library.SalGraphQlException)
        {
            if (_rows.Count == 0) _rows = [];
        }
        finally
        {
            _loaded = true;
            IsLoading = false;
        }
        Refresh();
    }

    private void Take(IReadOnlyList<AccountBattleReport> list)
    {
        var known = _rows.ToDictionary(r => Key(r.Report));
        _rows = list.Select(r => known.TryGetValue(Key(r), out var row) ? row : new ReportRowViewModel(r, _maps, _cache, Pick) { Avatar = _requests.AvatarFor("account", r.AccountName, r.AccountName, null) }).ToList();
    }

    private void Refresh()
    {
        var names = _rows.Select(r => r.Soldier).Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!Soldiers.Skip(1).SequenceEqual(names))
        {
            Soldiers.Clear();
            Soldiers.Add(AllSoldiers);
            foreach (var name in names) Soldiers.Add(name);
        }
        if (!Soldiers.Contains(_soldier)) _soldier = AllSoldiers;
        OnPropertyChanged(nameof(SoldierIndex));
        OnPropertyChanged(nameof(HasSoldiers));
        Show();
    }

    private void Pick(ReportRowViewModel row) => Selected = row;

    private void Show()
    {
        var games = _rows.Select(r => r.Report.Report.Game).Distinct().OrderBy(g => BattleReports.Games.ToList().IndexOf(g)).ToList();
        if (_game is not null && !games.Contains(_game) && _rows.Count > 0) _game = null;
        Games.Clear();
        if (games.Count > 1 || _game is not null)
        {
            Games.Add(new ReportGameChip(null, "All games", _game is null, new Command(() => { _game = null; Show(); })));
            foreach (var g in games)
                Games.Add(new ReportGameChip(g, ReportRowViewModel.GameName(g), _game == g, new Command(() => { _game = g; Show(); })));
        }

        var shown = _rows.Where(r => (_game is null || r.Report.Report.Game == _game) && (_soldier == AllSoldiers || r.Soldier == _soldier)).ToList();
        _shown = shown;
        UiTask.Run(UpdateSummaryAsync());
        Items.Clear();
        string? day = null;
        foreach (var row in shown)
        {
            var label = ReportRowViewModel.DayLabel(row.PlayedAt);
            if (label != day) { Items.Add(new ReportDay(label)); day = label; }
            Items.Add(row);
        }

        var want = _wantReport is { } w ? shown.FirstOrDefault(r => Key(r.Report) == Key(w)) : null;
        _wantReport = null;
        Selected = want ?? (Selected is { } s && shown.Contains(s) ? s : shown.FirstOrDefault());
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowsLoading));
        OnPropertyChanged(nameof(RefreshLabel));
        OnPropertyChanged(nameof(EmptyText));
    }

    private static string Key(AccountBattleReport r) => r.AccountId + "/" + r.Report.Game + "/" + r.Report.ReportId;
}
