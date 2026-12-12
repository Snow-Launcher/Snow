namespace Snow.Core.Game;

public sealed class RemovalWatch
{
    private bool _played;
    private bool _told;

    public bool NeedsNotice(GameStatus status, bool joinCardShows)
    {
        if (status.State == GameStatus.Connecting) _played = _told = false;
        else if (status.IsPlaying)
        {
            _played = true;
            _told = false;
        }
        if (!status.IsRemoval || _told || (joinCardShows && !_played)) return false;
        _told = true;
        return true;
    }
}
