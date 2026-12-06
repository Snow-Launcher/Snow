using Snow.Activation;
using Snow.Core.Auth;
using Snow.Core.Battlelog;

namespace Snow.App;

public sealed record SignInResult(StoredAccount Account, bool WasKnown);

public sealed class AccountSignIn(AccountStore store, OAuthOptions options)
{
    public async Task<SignInResult> SignInAsync(string? slotId, bool makeActive, Action<Uri> openBrowser, IReporter reporter, CancellationToken cancellationToken)
    {
        if (Environment.ProcessPath is { } exe && QrcScheme.Register(exe).Problem is { } schemeProblem)
            reporter.Warn($"{schemeProblem} Until then the browser can't hand the sign-in back to Snow.");

        var request = await AuthorizationRequestBuilder.BuildAsync(options, new PcSignProvider(), cancellationToken).ConfigureAwait(false);
        foreach (var fallback in PcSignProvider.HardwareFallbacks) reporter.Warn($"Device signature: {fallback}");
        openBrowser(request.Url);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var callback = await CallbackListener.WaitForCallbackAsync(options.LocalCallback, timeout.Token).ConfigureAwait(false);
        if (callback.State != request.State) throw new InvalidOperationException("The sign-in came back for another request; try again.");

        using var http = new HttpClient();
        var tokens = await new TokenClient(http, options).ExchangeCodeAsync(callback.Code, request.CodeVerifier, timeout.Token).ConfigureAwait(false);

        var (personaId, displayName) = await ReadPersonaAsync(tokens.AccessToken, timeout.Token).ConfigureAwait(false);

        var existing = await store.FindIdByPersonaIdAsync(personaId, timeout.Token).ConfigureAwait(false);
        var id = existing ?? slotId ?? store.NextFreeSlot();
        var account = new StoredAccount(id, displayName, personaId, tokens);
        await store.SaveAsync(account, timeout.Token).ConfigureAwait(false);
        if (makeActive) store.SetActiveId(id);
        return new SignInResult(account, existing is not null);
    }

    private static readonly TimeSpan[] PersonaRetryDelays = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8) };

    private static async Task<(string PersonaId, string? DisplayName)> ReadPersonaAsync(string accessToken, CancellationToken cancellationToken)
    {
        string? lastProblem = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var (personaId, displayName) = await BattlelogSession.GetPersonaAsync(accessToken, cancellationToken).ConfigureAwait(false);
                if (personaId is not null) return (personaId, displayName);
                lastProblem = "EA didn't list an EA ID persona for this account";
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException ||
                                       (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                lastProblem = ex.Message;
            }
            if (attempt >= PersonaRetryDelays.Length)
                throw new InvalidOperationException($"Signed in, but the account's EA ID couldn't be read ({lastProblem}). Nothing was saved; try signing in again.");
            await Task.Delay(PersonaRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
        }
    }
}
