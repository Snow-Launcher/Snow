using Snow.Content.Library;
using Snow.Core.Game;
using Snow.LocalServer.Lsx;

namespace Snow.App;

internal sealed class LauncherStarts(GameResolver resolver, Func<LaunchService> launcher, IReporter reporter, CancellationToken stop)
{
    public LsxAccount Attach(LsxAccount account) => account with { StartGameAsync = StartAsync };

    private async Task<string?> StartAsync(LsxStartGame request)
    {
        var (args, problem) = LauncherJoinArgs.Clean(request.CommandLine);
        if (args is null)
        {
            reporter.Warn($"A game asked Snow to start the game with content id {request.MultiplayerId} with \"{Shorten(request.CommandLine)}\", but {problem}, so Snow didn't start it.");
            return "Snow only starts a game to join a server.";
        }
        var profile = GameCatalogCache.KeyForContent(request.MultiplayerId) is { } key
            ? await resolver.ResolveAsync(key, reporter, stop).ConfigureAwait(false)
            : null;
        if (profile is null)
        {
            reporter.Warn($"A game asked Snow to start the game with content id {request.MultiplayerId}, which Snow doesn't know. Open it in Snow once, then try again.");
            return "Snow doesn't know that game.";
        }
        reporter.Info($"Starting {profile.DisplayName} to join a server, as the game asked: {args}");
        _ = LaunchAsync(profile, args);
        return null;
    }

    private static string Shorten(string text) => text.Length > 300 ? text[..300] + "..." : text;

    private async Task LaunchAsync(GameProfile profile, string args)
    {
        try { await launcher().LaunchAsync(profile, new LaunchOptions(GameArgs: args), reporter, stop).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or System.ComponentModel.Win32Exception)
        {
            reporter.Warn($"{profile.DisplayName} didn't start: {ex.Message}");
        }
    }
}
