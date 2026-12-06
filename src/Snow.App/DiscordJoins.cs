using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;
using Snow.Core.Platform;

namespace Snow.App;

public static class DiscordJoins
{
    public static readonly string[] Games = ["bf3", "bf4", "bfh"];
    private static readonly TimeSpan JoinWait = TimeSpan.FromSeconds(5);

    public static string? Secret(SnowPlay? play) =>
        play is { Game: var game } p && Games.Contains(game) && Guid.TryParse(p.Server, out var server)
            ? $"snow://{game}/join/{server:D}"
            : null;

    public static async Task<string?> GameForLinkAsync(string link, CancellationToken cancellationToken = default)
    {
        if (!DiscordLaunchScheme.IsLink(link)) return null;
        var appId = link[..link.IndexOf(':', StringComparison.Ordinal)]["discord-".Length..];
        foreach (var game in Games)
            if (await DiscordGames.AppIdAsync(game, cancellationToken).ConfigureAwait(false) == appId) return game;
        return null;
    }

    public static async Task<SnowLink?> WaitForJoinAsync(string game, CancellationToken cancellationToken = default)
    {
        if (await DiscordGames.AppIdAsync(game, cancellationToken).ConfigureAwait(false) is not { } appId) return null;
        using var ipc = await DiscordIpc.ConnectAsync(appId, cancellationToken).ConfigureAwait(false);
        if (ipc is null) return null;
        var secret = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ipc.Event += (evt, data) =>
        {
            if (evt == "ACTIVITY_JOIN") secret.TrySetResult(data?["secret"]?.GetValue<string>());
        };
        try
        {
            await ipc.SubscribeAsync("ACTIVITY_JOIN", cancellationToken).ConfigureAwait(false);
            var given = await secret.Task.WaitAsync(JoinWait, cancellationToken).ConfigureAwait(false);
            return Parse(given, game);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException) { return null; }
    }

    public static SnowLink? Parse(string? secret, string game)
    {
        if (secret is null || !SnowScheme.IsLink(secret)) return null;
        try
        {
            var link = SnowLink.Parse(secret);
            return link.GameAlias == game && link.Action == SnowAction.Join && link.ServerGuid is not null ? link with { Password = null } : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    public static async Task RegisterAsync(string appPath, CancellationToken cancellationToken = default)
    {
        foreach (var game in Games)
            if (await DiscordGames.AppIdAsync(game, cancellationToken).ConfigureAwait(false) is { } appId)
                DiscordLaunchScheme.Register(appId, appPath);
    }
}
