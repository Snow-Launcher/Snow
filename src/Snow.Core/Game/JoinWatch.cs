namespace Snow.Core.Game;

public enum JoinResult { NeverConnected, Joined, FailedWhileConnecting, Rejected }

public sealed class JoinWatch
{
    private bool _connected;
    private bool _played;
    private bool _errored;

    public void Saw(GameStatus status)
    {
        if (status.State == GameStatus.Connecting)
        {
            _connected = true;
            _played = false;
            _errored = false;
        }
        else if (status.IsPlaying)
        {
            _played = true;
        }
        if (status.Error is not null) _errored = true;
    }

    public JoinResult Result =>
        _played ? JoinResult.Joined
        : _errored ? JoinResult.Rejected
        : _connected ? JoinResult.FailedWhileConnecting
        : JoinResult.NeverConnected;

    public string? Summary(string where) => Result switch
    {
        JoinResult.Joined => $"{where}: joined.",
        JoinResult.FailedWhileConnecting => $"{where}: the game closed while connecting, with no reason given.",
        _ => null,
    };
}
