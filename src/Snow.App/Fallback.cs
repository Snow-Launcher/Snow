using System.Text.Json;
using Snow.Content.Library;
using Snow.Content.Social.Presence;

namespace Snow.App;

public static class Fallback
{
    public static bool IsExpected(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or TimeoutException or JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException or SalGraphQlException or PresenceException;

    public static void Report(IReporter? reporter, string what, Exception ex)
    {
        if (!IsExpected(ex)) reporter?.Warn($"{what} failed unexpectedly ({ex.GetType().Name}: {ex.Message}); carrying on without it.");
    }
}
