using Snow.Core.Battlelog;

namespace Snow.App;

public sealed class BattlelogSessions
{
    private readonly SnowSession _session;
    private readonly KeptSessions<BattlelogSession> _kept;

    internal BattlelogSessions(SnowSession session)
    {
        _session = session;
        _kept = new KeptSessions<BattlelogSession>(SignInAsync, battlelog => battlelog.IsSignedInAsync(CancellationToken.None), TimeProvider.System);
    }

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
        return await BattlelogSession.CreateAsync(token, CancellationToken.None).ConfigureAwait(false);
    }
}
