namespace Snow.App;

public enum JoinStage
{
    StartingSteam,
    Finding,
    Reserving,
    Queued,
    Launching,
    Switching,
    Failed,
}

public sealed record JoinUpdate(JoinStage Stage, string? Server, string? Detail, int? QueuePosition = null)
{
    public string? Game { get; init; }
    public string? ServerGuid { get; init; }

    public int? QueueTotal { get; init; }
}

public interface IJoinReporter : IReporter
{
    void Join(JoinUpdate update);
}
