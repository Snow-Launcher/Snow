namespace Snow.Core.Game;

public interface IStatePipeRelay
{
    Task<Stream?> ConnectAsync(string pipeName, CancellationToken cancellationToken);
}
