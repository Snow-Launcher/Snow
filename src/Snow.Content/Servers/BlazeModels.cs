namespace Snow.Content.Servers;

public enum BlazePlayerState
{
    Reserved = 0,
    Queued = 1,
    Connecting = 2,
    Migrating = 3,
    Playing = 4,
    Leaving = 5,
}

public sealed record BlazePlayer(string Name, long PersonaId, int Team, int Rank, int? Ping, BlazePlayerState State)
{
    public DateTimeOffset? JoinedAt { get; init; }

    public bool Premium { get; init; }

    public bool Commander { get; init; }

    public bool Spectator { get; init; }
}

public sealed class BlazeException : Exception
{
    public BlazeException() { }
    public BlazeException(string message) : base(message) { }
    public BlazeException(string message, Exception inner) : base(message, inner) { }
    public BlazeException(string message, long errorCode) : base(message) => ErrorCode = errorCode;

    public long ErrorCode { get; }
}
