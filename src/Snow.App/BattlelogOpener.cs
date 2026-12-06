using Snow.Core.Battlelog;

namespace Snow.App;

public static class BattlelogOpener
{
    public static async Task<string?> SignInUrlAsync(SnowSession session, string section, CancellationToken cancellationToken = default)
    {
        var token = await session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        return token is null ? null : await BattlelogSession.BrowserSignInUrlAsync(token, section, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string?> OpenAsync(SnowSession session, string section, CancellationToken cancellationToken = default) =>
        await SignInUrlAsync(session, section, cancellationToken).ConfigureAwait(false) is { } url ? BattlelogBrowser.Open(url) : null;
}
