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
