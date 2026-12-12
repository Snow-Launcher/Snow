using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.LocalServer.Battlelog;

public sealed class BattlelogGameState
{
    private static readonly TimeSpan AlertHold = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AlertWaits = TimeSpan.FromMinutes(2);

    private readonly object _gate = new();
    private (string Line, DateTime Until, bool Asked)? _alert;
    private int _generation;
    private volatile string? _latestState;
    private volatile bool _everStarted;
    private volatile string _tag = "";
    private volatile string _processName = "";
    private CancellationTokenSource? _cts;
    private readonly bool _verbose;

    private volatile bool _synthetic;
    private volatile bool _multiplayer = true;
    private DateTime? _aliveSince;
    private DateTime? _onServerSince;
    private int _sdkConnections;
    private DateTime? _sdkConnectedAt;
    private DateTime? _loggedInAt;
    private DateTime? _inLevelAt;
    private DateTime? _leftLevelAt;
    private string? _lastSynthesized;
    private volatile string? _personaId;

    public string? PersonaId { get => _personaId; set => _personaId = value; }

    public void ReportOnServer()
    {
        lock (_gate)
        {
            if (_inLevelAt is null) _onServerSince ??= DateTime.UtcNow;
        }
        Trace("Battlelog shows you on a server");
    }

    public void ReportGameConnected()
    {
        lock (_gate)
        {
            if (_sdkConnections++ == 0) _sdkConnectedAt = DateTime.UtcNow;
        }
        Trace("the game connected to Snow's LSX");
    }

    public void ReportGameDisconnected()
    {
        lock (_gate)
        {
            if (_sdkConnections == 0 || --_sdkConnections > 0) return;
            _sdkConnectedAt = null;
            _loggedInAt = null;
            _aliveSince = null;
            ForgetLevel();
        }
        Trace("the game closed its LSX connection");
    }

    public void ReportGamePresence(string? richPresence)
    {
        var kind = WineGameStates.Classify(richPresence);
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            _loggedInAt ??= now;
            if (kind == GamePresenceKind.InLevel)
            {
                _inLevelAt ??= now;
                _leftLevelAt = null;
            }
            else if (kind == GamePresenceKind.Menu && _inLevelAt is not null)
            {
                ForgetLevel();
                _leftLevelAt = now;
            }
        }
        Trace($"game presence \"{richPresence}\" ({kind})");
    }

    private void ForgetLevel()
    {
        _onServerSince = null;
        _inLevelAt = null;
        _leftLevelAt = null;
    }

    private void Trace(string message)
    {
        if (_verbose && _synthetic) Console.Error.WriteLine($"[4219] {message}");
    }

    public BattlelogGameState(bool verbose = false) => _verbose = verbose;

    public void StartTracking(string pipeName, string processName, string tag, bool multiplayer = true, IStatePipeRelay? relay = null)
    {
        int generation;
        CancellationTokenSource cts;
        lock (_gate)
        {
            try { _cts?.Cancel(); } catch { }
            generation = ++_generation;
            _tag = tag;
            _processName = processName;
            _latestState = null;
            _alert = null;
            _everStarted = false;
            _synthetic = Wine.IsNeeded;
            _multiplayer = multiplayer;
            _aliveSince = null;
            _lastSynthesized = null;
            ForgetLevel();
            if (_sdkConnections == 0)
            {
                _sdkConnectedAt = null;
                _loggedInAt = null;
            }
            _cts = cts = new CancellationTokenSource();
        }
        _ = TrackAsync(pipeName, processName, relay, generation, cts.Token);
    }

    public void Stop()
    {
        lock (_gate)
        {
            try { _cts?.Cancel(); } catch { }
            _cts = null;
            _generation++;
        }
    }

    private async Task TrackAsync(string pipeName, string processName, IStatePipeRelay? relay, int generation, CancellationToken ct)
    {
        var watcher = new GameWatcher(pipeName, processName, _tag, relay);
        watcher.Event += e =>
        {
            if (Volatile.Read(ref _generation) != generation) return;
            if (e.Kind == "state")
            {
                Receive(e.Detail, DateTime.UtcNow);
            }
            else if (_verbose && e.Kind == "pipe") Console.Error.WriteLine($"[pipe] {e.Detail}");
            else if (_verbose && e.Kind == "raw") Console.Error.WriteLine($"[pipe] bytes {e.Detail}");
        };
        try { await watcher.RunAsync(ct); } catch { }
    }

    internal void Receive(string state, DateTime now)
    {
        if (state == "StateChanged") return;
        if (state.StartsWith("Alert ", StringComparison.Ordinal))
            lock (_gate) _alert = (state, now + AlertWaits, false);
        _latestState = state;
    }

    public (int Code, string Body) Build() => Build(IsRunning(_processName), DateTime.UtcNow);

    internal (int Code, string Body) Build(bool alive, DateTime now)
    {
        if (alive) _everStarted = true;
        lock (_gate)
            if (_alert is { } alert && now < alert.Until)
            {
                if (!alert.Asked) _alert = alert with { Until = now + AlertHold, Asked = true };
                return (200, $"{_tag}-GAME\t{ToStreamLine(alert.Line)}");
            }
        var state = _latestState ?? (alive && _synthetic ? Synthesized() : null);

        if (alive)
        {
            if (state is null) return (502, "null");
            return (200, $"{_tag}-GAME\t{ToStreamLine(state)}");
        }

        return _everStarted ? (200, $"{_tag}-GAME\tStateChanged\tGAMEISGONE") : (502, "null");
    }

    private static bool IsRunning(string processName) => GameProcesses.IsRunning(processName);

    internal static string ToStreamLine(string state) =>
        state
            .Replace(" : S", "\tS", StringComparison.Ordinal)
            .Replace(" : ERR", "\tERR", StringComparison.Ordinal)
            .Replace(' ', '\t')
            .Replace(":\tERR", "\tERR", StringComparison.Ordinal);

    private string Synthesized()
    {
        var now = DateTime.UtcNow;
        WineGameSignals signals;
        lock (_gate)
        {
            signals = new WineGameSignals(_aliveSince ??= now, _multiplayer, _sdkConnectedAt, _loggedInAt,
                _onServerSince, _inLevelAt, _leftLevelAt);
        }
        var step = WineGameStates.Step(signals, now);
        if (step != _lastSynthesized)
        {
            _lastSynthesized = step;
            Trace($"Battlelog now shows {step}");
        }
        var persona = step is WineGameStates.Starting or WineGameStates.NotLoggedIn ? "0" : _personaId ?? "0";
        return $"StateChanged : {step} State_ClaimReservation {persona}";
    }
}
