using Snow.App;

namespace Snow.Gui.ViewModels;

public sealed class ServerGameChoice(string id, string label, string name, Action<ServerGameChoice> choose) : ObservableObject
{
    private bool _checked;

    public string Id => id;
    public string Label => label;
    public string Name => name;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (!Set(ref _checked, value)) return;
            if (value) choose(this);
        }
    }
}

public enum ServerChip { All, Favorites, Recent, Friends }

public sealed class ServerItemViewModel(GameServer server, bool favorite, bool recent) : ObservableObject
{
    private bool _selected;

    public GameServer Server { get; private set; } = server;
    public GameServer Shown { get; private set; } = server;

    public bool IgnoresBots
    {
        get => _ignoresBots;
        set
        {
            if (!Set(ref _ignoresBots, value)) return;
            Shown = value ? Server.WithoutBots() : Server;
            OnPropertyChanged(nameof(Players));
        }
    }
    private bool _ignoresBots;

    public string Name => Server.DisplayName;
    public string Detail => string.Join(" · ", new[] { Server.ModeLabel, Server.MapLabel ?? Server.Map, Server.BotsText }.Where(x => !string.IsNullOrEmpty(x)));
    public string Players => $"{Shown.Players}";
    public string MaxPlayers => $"/{Server.MaxPlayers}";
    public bool IsFull => Server.Players >= Server.MaxPlayers;
    public string Queue => Server.Queue > 0 ? $"+{Server.Queue}" : "";
    public bool HasQueue => Server.Queue > 0;
    public string Ping => Server.Ping is { } p ? $"{p}" : "–";

    public bool HasPingColumn => !ServerBrowser.IsGatewayGame(Server.Game);
    public bool HasPassword => Server.Password;
    public bool HasFriends => Server.Friends.Count > 0;
    public string FriendsText => Server.Friends.Count switch { 0 => "", 1 => Server.Friends[0], var n => $"{Server.Friends[0]} +{n - 1}" };
    public bool IsFavorite { get; set; } = favorite;
    public bool IsRecent => recent;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    public string? MatchedPlayer { get => _matchedPlayer; set { if (Set(ref _matchedPlayer, value)) OnPropertyChanged(nameof(HasMatchedPlayer)); } }
    private string? _matchedPlayer;
    public bool HasMatchedPlayer => MatchedPlayer is not null;

    public bool IsCurrent { get => _current; set => Set(ref _current, value); }
    private bool _current;

    public void Update(GameServer server)
    {
        Server = server;
        Shown = IgnoresBots ? server.WithoutBots() : server;
        OnPropertyChanged(string.Empty);
    }
}

public sealed record PlayerRow(int Place, string Name, string Squad, int Score, int Kills, int Deaths, string Ping, bool IsFriend,
    Command OpenProfile, Command Join, bool HasProfile)
{
    public Command? AddFriend { get; init; }

    public Command? Message { get; init; }
    public Command? OpenEaProfile { get; init; }

    public Command? CopyName { get; init; }

    public Command? Block { get; init; }
    public bool CanBlock => !IsMine;

    public string? ClanTag { get; init; }
    public string? AccountName { get; init; }
    public string ClanText => ClanTag is { Length: > 0 } t ? $"[{t}]" : "";
    public string AccountText => AccountName is { Length: > 0 } a && !a.Equals(Name, StringComparison.OrdinalIgnoreCase) ? a : "";

    public bool IsPending { get; init; }

    public Command? WithdrawRequest { get; init; }

    public AvatarView? Avatar { get; init; }

    public RankView? RankIcon { get; init; }
    public bool HasRankIcon => RankIcon is not null;

    public bool IsYou { get; init; }
    public bool IsYourAccount { get; init; }
    public bool IsMine => IsYou || IsYourAccount;

    public bool IsBot { get; init; }
    public bool IsSearched { get; init; }
    public bool Joinable { get; init; } = true;
    public bool LeftEarly { get; init; }
    public bool CanJoin => Joinable && !IsMine;
    public bool CanAddFriend => !IsMine && !IsFriend && !IsPending;
    private string? MineText => IsYou ? "You" : IsYourAccount ? "Your account" : null;

    public bool Unteamed { get; init; }

    public PlayerState State { get; init; }

    public string StateText => StateLabel(State);

    internal static string StateLabel(PlayerState state) => state is PlayerState.Playing or PlayerState.TeamUnknown ? "" : ServerPlayer.Label(state);

    public bool HasScores { get; init; } = true;
    public bool HasRanks { get; init; } = true;
    public bool ShowsRank => !HasScores && HasRanks;

    public int Rank { get; init; }
    public bool Premium { get; init; }
    public TimeSpan? OnServer { get; init; }
    public string OnServerText => OnServer is { } t ? Duration(t) : "–";
    public string RankText => Rank > 0 ? $"{Rank}" : "–";

    private static string Duration(TimeSpan t) =>
        t.TotalMinutes < 1 ? "<1m" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m" : $"{(int)t.TotalHours}h {t.Minutes:00}m";

    public string Summary => Unteamed
        ? string.Join(" · ", new[] { MineText ?? "", ClanText, AccountText.Length > 0 ? $"EA name {AccountText}" : "", StateText }.Where(x => x.Length > 0))
        : !HasScores ? string.Join(" · ", new[]
        {
            MineText, ClanText.Length > 0 ? ClanText : null, Rank > 0 ? $"Rank {Rank}" : null, Premium ? "Premium" : null,
            OnServer is { } t ? $"on the server for {Duration(t)}" : null, Ping is { Length: > 0 } and not "–" ? $"{Ping} ms" : null,
        }.Where(x => x is not null))
        : string.Join(" · ", new[]
        {
            MineText, SquadText == "–" ? "No squad" : $"Squad {SquadText}", $"{Score:N0} points", $"{Kills}/{Deaths}", Ping is { Length: > 0 } and not "–" ? $"{Ping} ms" : null,
        }.Where(x => x is not null));

    public string Kd => $"{Kills}/{Deaths}";

    public string SquadText => string.IsNullOrWhiteSpace(Squad) || Squad.Equals("No squad", StringComparison.OrdinalIgnoreCase) ? "–" : Squad;
}

public sealed class RotationTileViewModel(RotationEntry entry) : ObservableObject
{
    private Avalonia.Media.Imaging.Bitmap? _picture;

    public string Map => entry.Map;
    public string Mode => entry.Mode ?? "";
    public bool IsCurrent => entry.Current;
    public string? Badge => entry.Current ? "Now" : entry.Next ? "Next" : null;
    public bool HasBadge => Badge is not null;

    public Avalonia.Media.Imaging.Bitmap? Picture { get => _picture; set => Set(ref _picture, value); }
}

public sealed record TeamView(string Name, IReadOnlyList<PlayerRow> Players, int? Tickets)
{
    public bool HasScores => Players.Count == 0 || Players[0].HasScores;
    public bool ShowsRank => !HasScores && (Players.Count == 0 || Players[0].HasRanks);

    public bool Won { get; init; }

    public string Count
    {
        get
        {
            var bots = Players.Count(p => p.IsBot);
            var people = Players.Count - bots;
            return (people == 1 ? "1 player" : $"{people} players") + (bots switch { 0 => "", 1 => " · 1 bot", _ => $" · {bots} bots" });
        }
    }

    public string TicketsText => Tickets is { } t ? (t == 1 ? "1 ticket" : $"{t} tickets") : "";
    public bool HasTickets => Tickets is not null;
}
