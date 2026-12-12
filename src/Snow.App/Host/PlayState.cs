using Snow.Content.Social.Presence;
using Snow.Core.Game;
using Snow.LocalServer.Lsx;

namespace Snow.App;

internal enum PlayChange
{
    NewGame,
    SameGame,
    Server,
    GamePresence,
}

public sealed record PlaySession(GameProfile Game, SnowPlay? Server, LsxPresence? GamePresence, DateTimeOffset Since, bool FoundRunning = false);

internal sealed class PlayState
{
    private readonly object _gate = new();
    private readonly List<PlaySession> _sessions = new();
    private volatile string? _activity;
    private readonly Dictionary<string, (SnowPlay Play, DateTimeOffset At)> _pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan PendingFor = TimeSpan.FromMinutes(5);

    private PlaySession? Main { get { lock (_gate) return _sessions.Count > 0 ? _sessions[^1] : null; } }

    public GameProfile? Game => Main?.Game;

    public SnowPlay? Server => Main?.Server;

    public LsxPresence? GamePresence => Main?.GamePresence;

    private readonly HashSet<string> _fromBattlelog = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, DateTimeOffset> _startedAt = new(StringComparer.OrdinalIgnoreCase);

    public bool StartedSince(string gameId, DateTimeOffset since)
    {
        lock (_gate) return _startedAt.TryGetValue(gameId, out var at) && at > since;
    }

    public bool IsFromBattlelog(string gameId) { lock (_gate) return _fromBattlelog.Contains(gameId); }

    public void SetFromBattlelog(string gameId, bool value)
    {
        lock (_gate)
            if (value) _fromBattlelog.Add(gameId);
            else _fromBattlelog.Remove(gameId);
    }

    public IReadOnlyList<PlaySession> Sessions { get { lock (_gate) return _sessions.ToList(); } }

    public string? Activity { get => _activity; set => _activity = value; }

    public DateTimeOffset Since => Main?.Since ?? default;

    public event Action<GameProfile?>? GameChanged;

    public event Action<SnowPlay?>? ServerChanged;

    public event Action<PlayChange>? Changed;

    public void Start(GameProfile profile, bool foundRunning = false)
    {
        bool newGame, mainChanged, serverChanged;
        SnowPlay? server;
        lock (_gate)
        {
            if (!foundRunning) _startedAt[profile.Id] = DateTimeOffset.UtcNow;
            var before = _sessions.Count > 0 ? _sessions[^1] : null;
            var index = _sessions.FindIndex(s => s.Game.Id == profile.Id);
            newGame = index < 0;
            SnowPlay? pending = _pending.Remove(profile.Id, out var early) && DateTimeOffset.UtcNow - early.At < PendingFor ? early.Play : null;
            var session = newGame ? new PlaySession(profile, pending, null, DateTimeOffset.UtcNow, foundRunning)
                : _sessions[index] with { Game = profile, Server = pending ?? _sessions[index].Server };
            if (!newGame) _sessions.RemoveAt(index);
            _sessions.Add(session);
            mainChanged = before?.Game.Id != profile.Id;
            server = session.Server;
            serverChanged = mainChanged && before?.Server != server;
        }
        if (mainChanged || newGame) GameChanged?.Invoke(profile);
        if (serverChanged) ServerChanged?.Invoke(server);
        Changed?.Invoke(newGame ? PlayChange.NewGame : PlayChange.SameGame);
    }

    public bool Activate(string gameId)
    {
        PlaySession session;
        lock (_gate)
        {
            var index = _sessions.FindIndex(r => r.Game.Id == gameId);
            if (index < 0 || index == _sessions.Count - 1) return false;
            session = _sessions[index];
            _sessions.RemoveAt(index);
            _sessions.Add(session);
        }
        GameChanged?.Invoke(session.Game);
        ServerChanged?.Invoke(session.Server);
        Changed?.Invoke(PlayChange.NewGame);
        return true;
    }

    public void Stop(GameProfile profile)
    {
        PlaySession? main;
        bool wasMain;
        lock (_gate)
        {
            var index = _sessions.FindIndex(s => s.Game.Id == profile.Id);
            if (index < 0) return;
            wasMain = index == _sessions.Count - 1;
            _sessions.RemoveAt(index);
            main = _sessions.Count > 0 ? _sessions[^1] : null;
        }
        if (wasMain)
        {
            GameChanged?.Invoke(main?.Game);
            ServerChanged?.Invoke(main?.Server);
        }
        Changed?.Invoke(wasMain ? PlayChange.NewGame : PlayChange.SameGame);
    }

    public bool ReportServer(SnowPlay? play)
    {
        bool isMain;
        lock (_gate)
        {
            var index = play is null ? _sessions.Count - 1 : _sessions.FindLastIndex(s => s.Game.Id == play.Game);
            if (index < 0)
            {
                if (play is null) { var had = _pending.Count > 0; _pending.Clear(); return had; }
                if (_pending.TryGetValue(play.Game, out var known) && known.Play == play) return false;
                _pending[play.Game] = (play, DateTimeOffset.UtcNow);
                return true;
            }
            if (_sessions[index].Server == play) return false;
            _sessions[index] = _sessions[index] with { Server = play };
            isMain = index == _sessions.Count - 1;
        }
        if (isMain) ServerChanged?.Invoke(play);
        Changed?.Invoke(PlayChange.Server);
        return true;
    }

    public bool ReportGamePresence(LsxPresence presence)
    {
        lock (_gate)
        {
            if (_sessions.Count == 0) return false;
            var index = presence.TitleId is { Length: > 0 } offer
                ? _sessions.FindLastIndex(r => string.Equals(r.Game.OfferId, offer, StringComparison.OrdinalIgnoreCase))
                : -1;
            if (index < 0) index = _sessions.Count - 1;
            if (presence.RichPresence == _sessions[index].GamePresence?.RichPresence) return false;
            _sessions[index] = _sessions[index] with { GamePresence = presence };
        }
        Changed?.Invoke(PlayChange.GamePresence);
        return true;
    }
}

internal sealed class FriendRoster
{
    private volatile IReadOnlyList<Snow.Content.Social.EaPlayer>? _list;

    public PresenceBook Presence { get; } = new();

    public IReadOnlyList<Snow.Content.Social.EaPlayer>? List { get => _list; set => _list = value; }
}
