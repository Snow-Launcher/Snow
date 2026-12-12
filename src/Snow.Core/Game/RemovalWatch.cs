namespace Snow.Core.Game;

public sealed class RemovalWatch
{
    private bool _played;
    private bool _told;

    public DateTimeOffset ConnectingSince { get; private set; }

    public bool NeedsNotice(GameStatus status, bool joinCardShows)
    {
        if (status.State == GameStatus.Connecting)
        {
            _played = _told = false;
            ConnectingSince = status.At;
        }
        else if (status.IsPlaying)
        {
            _played = true;
            _told = false;
        }
        var lost = status.IsLostConnection && !(_played && status.IsClosedByPlayer);
        if (!(status.IsRemoval || lost) || _told || (joinCardShows && !_played)) return false;
        _told = true;
        return true;
    }
}
