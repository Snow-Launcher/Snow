using Snow.Core.Auth;
using Snow.Core.Battlelog;

namespace Snow.App;

public sealed class BattlelogSessions
{
    private readonly SnowSession _session;
    private readonly KeptSessions<Who, BattlelogSession> _kept;
    private readonly BattlelogAccessLog _log;

    internal sealed record Who(string Slot, string? PersonaId)
    {
        public static Who Of(StoredAccount account) => new(account.Id, account.PersonaId);

        public string Key => PersonaId ?? Slot;
    }

    internal BattlelogSessions(SnowSession session)
    {
        _session = session;
        _kept = new KeptSessions<Who, BattlelogSession>(SignInAsync, StillSignedInAsync, TimeProvider.System);
        _log = new BattlelogAccessLog(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "battlelog-games.json"), message => Noted?.Invoke(message));
    }

    public event Action<string>? Noted;

    public async Task<BattlelogSession> GetAsync(CancellationToken cancellationToken) =>
        await GetForAsync(_session.Store.GetActiveId() ?? throw new InvalidOperationException("Not signed in."), cancellationToken).ConfigureAwait(false);

    public async Task<BattlelogSession> GetForAsync(string accountId, CancellationToken cancellationToken, bool recheck = false)
    {
        var account = await _session.Store.LoadAsync(accountId, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("Not signed in.");
        return await _kept.GetAsync(Who.Of(account), recheck, cancellationToken).ConfigureAwait(false);
    }

    public void Forget(BattlelogSession battlelog) => _kept.Forget(battlelog);

    private async Task<BattlelogSession> SignInAsync(Who who)
    {
        var token = await _session.GetAccessTokenForAsync(who.Slot, CancellationToken.None).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("This account is signed out; sign in again.");
        var battlelog = await BattlelogSession.CreateAsync(token, CancellationToken.None).ConfigureAwait(false);
        _log.SignedIn(who.Key, battlelog.PersonaName, battlelog.Owned);
        try { await StillSignedInAsync(who, battlelog).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        return battlelog;
    }

    private async Task<bool> StillSignedInAsync(Who who, BattlelogSession battlelog)
    {
        if (await battlelog.OwnFeedAsync(CancellationToken.None).ConfigureAwait(false) is not { } feed) return false;
        _log.SawFeed(who.Key, battlelog.PersonaName, feed);
        return true;
    }
}
