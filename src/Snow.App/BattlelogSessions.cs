using Snow.Core.Battlelog;

namespace Snow.App;

public sealed class BattlelogSessions
{
    private readonly SnowSession _session;
    private readonly KeptSessions<BattlelogSession> _kept;

    private readonly BattlelogAccessLog _log;

    internal BattlelogSessions(SnowSession session)
    {
        _session = session;
        _kept = new KeptSessions<BattlelogSession>(SignInAsync, StillSignedInAsync, TimeProvider.System);
        _log = new BattlelogAccessLog(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "battlelog-games.json"), message => Noted?.Invoke(message));
    }

    public event Action<string>? Noted;

    public Task<BattlelogSession> GetAsync(CancellationToken cancellationToken) =>
        _session.Store.GetActiveId() is { } id
            ? GetForAsync(id, cancellationToken)
            : Task.FromException<BattlelogSession>(new InvalidOperationException("Not signed in."));

    public Task<BattlelogSession> GetForAsync(string accountId, CancellationToken cancellationToken, bool recheck = false) =>
        _kept.GetAsync(accountId, recheck, cancellationToken);

    public void Forget(BattlelogSession battlelog) => _kept.Forget(battlelog);

    private async Task<BattlelogSession> SignInAsync(string accountId)
    {
        var token = await _session.GetAccessTokenForAsync(accountId, CancellationToken.None).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("This account is signed out; sign in again.");
        var battlelog = await BattlelogSession.CreateAsync(token, CancellationToken.None).ConfigureAwait(false);
        _log.SignedIn(accountId, battlelog.PersonaName, battlelog.Owned);
        try { await StillSignedInAsync(accountId, battlelog).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        return battlelog;
    }

    private async Task<bool> StillSignedInAsync(string accountId, BattlelogSession battlelog)
    {
        if (await battlelog.OwnFeedAsync(CancellationToken.None).ConfigureAwait(false) is not { } feed) return false;
        _log.SawFeed(accountId, battlelog.PersonaName, feed);
        return true;
    }
}
