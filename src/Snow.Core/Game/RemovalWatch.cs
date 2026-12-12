namespace Snow.Core.Game;

public sealed class RemovalWatch
{
    private bool _played;

    public bool EndsMatch(GameStatus status)
    {
        if (status.IsPlaying) _played = true;
        else if (status.State == GameStatus.Connecting) _played = false;
        if (!_played || !status.IsRemoval) return false;
        _played = false;
        return true;
    }
}
