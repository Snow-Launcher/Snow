namespace Snow.Content.Library;

public sealed class DownloadLimitException() : InvalidOperationException(
    "EA has paused new downloads for this account: too many were started recently (CG_LIMIT_EXCEEDED). " +
    "It lifts by itself, usually within about a day. Downloads already on disk are kept, so starting again later carries on.")
{
    public static bool Matches(string message) => message.Contains("CG_LIMIT_EXCEEDED", StringComparison.OrdinalIgnoreCase);
}
