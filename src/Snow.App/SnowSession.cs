using Snow.Core.Auth;
using Snow.Content.Library;

namespace Snow.App;

public sealed class SnowSession
{
    public SnowSession(AccountStore store, OAuthOptions options)
    {
        Store = store;
        Options = options;
        Battlelog = new BattlelogSessions(this);
    }

    public AccountStore Store { get; }
    public OAuthOptions Options { get; }
    public BattlelogSessions Battlelog { get; }

    public Task<StoredAccount?> GetAccountAsync(CancellationToken cancellationToken = default) =>
        Store.GetActiveAsync(cancellationToken);

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
        Store.GetActiveId() is { } id ? await GetAccessTokenForAsync(id, cancellationToken).ConfigureAwait(false) : null;

    public async Task<string?> GetAuthCodeAsync(string clientId, CancellationToken cancellationToken = default) =>
        Store.GetActiveId() is { } id ? await GetAuthCodeForAsync(id, clientId, cancellationToken).ConfigureAwait(false) : null;

    public async Task<string?> GetAuthCodeForAsync(string accountId, string clientId, CancellationToken cancellationToken = default)
    {
        if (await GetAccessTokenForAsync(accountId, cancellationToken).ConfigureAwait(false) is not { } token) return null;
        var pcSign = await Task.Run(PcSignProvider.Create, cancellationToken).ConfigureAwait(false);
        return await NucleusAuthCode.ExchangeAsync(Options.AuthorizeEndpoint, clientId, token, pcSign, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> GetAccessTokenForAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var account = await Store.LoadAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null) return null;
        if (!account.Tokens.IsExpired(RefreshMargin)) return account.Tokens.AccessToken;

        await RefreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            account = await Store.LoadAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (account is null) return null;
            if (!account.Tokens.IsExpired(RefreshMargin)) return account.Tokens.AccessToken;
            if (account.Tokens.RefreshToken is null) return null;

            var refreshed = await new TokenClient(Http, Options)
                .RefreshAsync(account.Tokens.RefreshToken, cancellationToken).ConfigureAwait(false);
            await Store.SaveAsync(account with { Tokens = refreshed }, cancellationToken).ConfigureAwait(false);
            return refreshed.AccessToken;
        }
        finally
        {
            RefreshGate.Release();
        }
    }

    public async Task<(string? Token, bool Offline)> GetLaunchTokenAsync(CancellationToken cancellationToken = default)
    {
        try { return (await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false), false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var account = await Store.GetActiveAsync(cancellationToken).ConfigureAwait(false);
            return (account?.Tokens.AccessToken, account is not null);
        }
    }

    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(2);

    private static readonly SemaphoreSlim RefreshGate = new(1, 1);

    private static readonly HttpClient Http = new();

    public async Task<SalGraphQlClient?> CreateSalForAsync(string accountId, CancellationToken cancellationToken = default) =>
        await GetAccessTokenForAsync(accountId, cancellationToken).ConfigureAwait(false) is { } token ? new SalGraphQlClient(token, SalHttp) : null;

    public async Task<SalGraphQlClient?> CreateSalAsync(CancellationToken cancellationToken = default) =>
        await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is { } token ? new SalGraphQlClient(token, SalHttp) : null;

    public async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken = default) =>
        await CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();

    private static readonly HttpClient SalHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
}
