using Snow.Activation;
using Snow.Content.Library;
using Snow.Core.Auth;
using Snow.Core.Ea;
using Snow.Core.Game;
using Snow.LocalServer.Lsx;

namespace Snow.App;

public sealed class LsxAccountFactory(InstallLocator locator, ISettingsStore settingsStore)
{
    public LsxAccount Create(SnowSession session, StoredAccount account, IReadOnlyCollection<GameProfile> games, IReporter reporter)
    {
        var pcSign = new Lazy<string>(PcSignProvider.Create);
        var offers = new AddonOffers(session.CreateSalAsync);

        return new LsxAccount
        {
            UserId = account.Id,
            GetIdentityAsync = async () =>
            {
                try
                {
                    var sal = await session.CreateSalAsync().ConfigureAwait(false) ?? throw new InvalidOperationException("not signed in");
                    var me = (await sal.RawQueryAsync("query { me { pd country } }", null, CancellationToken.None).ConfigureAwait(false)).GetProperty("me");
                    var identity = new LsxIdentity(me.GetProperty("pd").GetString() ?? account.Id,
                        me.TryGetProperty("country", out var c) && c.GetString() is { Length: 2 } country ? country.ToUpperInvariant() : "US");
                    KnownIdentity.Save(account.Id, identity);
                    return identity;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SalGraphQlException && KnownIdentity.Load(account.Id) is { } known)
                {
                    reporter.Info("[lsx] offline: answering with your identity from the last time online.");
                    return known;
                }
            },
            IsOnlineAsync = () => Connectivity.CanReachEaAsync(),
            PersonaId = account.PersonaId ?? "",
            PlayerName = account.DisplayName ?? "player",
            GetAuthTokenAsync = async () =>
            {
                try
                {
                    var (token, offline) = await session.GetLaunchTokenAsync().ConfigureAwait(false);
                    if (offline) reporter.Info("[lsx] GetAuthToken: EA unreachable; answering with the last access token.");
                    return token ?? "";
                }
                catch (Exception ex) { reporter.Warn($"[lsx] GetAuthToken: couldn't get an access token: {ex.Message}"); return ""; }
            },
            GetAuthCodeAsync = async clientId =>
            {
                if (string.IsNullOrEmpty(clientId)) return "";
                try
                {
                    var token = await session.GetAccessTokenAsync().ConfigureAwait(false);
                    if (token is null) return "";
                    var code = await NucleusAuthCode.ExchangeAsync(
                        session.Options.AuthorizeEndpoint, clientId, token, pcSign.Value, CancellationToken.None).ConfigureAwait(false);
                    if (code is null) reporter.Warn($"[lsx] GetAuthCode: EA returned no code for client '{clientId}' (token/sign rejected?).");
                    return code ?? "";
                }
                catch (Exception ex) { reporter.Warn($"[lsx] GetAuthCode failed for '{clientId}': {ex.Message}"); return ""; }
            },
            GetLicenseAsync = LicenseFetcher(session, games, reporter),
            GetLanguage = contentId =>
            {
                var settings = settingsStore.Load();
                var profile = GameFor(games, contentId);
                if (profile is not null && locator.Locate(profile, null) is { } install) return settings.LanguageFor(profile, install.InstallDir);
                return settings.Language ?? GameLanguage.SystemLocale();
            },
            GetGameInfo = contentId =>
            {
                var profile = GameFor(games, contentId);
                if (profile is null || locator.Locate(profile, null) is not { } install) return null;
                return new LsxGameInfo(profile.DisplayName, InstalledBuild.Read(install.InstallDir).Version, [.. GameLanguage.Available(install.InstallDir).Order(StringComparer.Ordinal)]);
            },
            GetOffersAsync = async (masterTitleId, offerIds) => (await offers.GetAsync(masterTitleId, offerIds).ConfigureAwait(false))
                .Select(o => new LsxOffer(o.OfferId, o.Name, o.Type, o.Description, o.Owned, o.CanPurchase, !o.Published, o.PublishedDate,
                    o.Price, o.ListPrice, o.DisplayPrice, o.DisplayListPrice, o.Currency, o.Discounted)).ToList(),
            GetEntitlementsAsync = async group =>
            {
                try
                {
                    using var sal = await session.CreateSalAsync().ConfigureAwait(false);
                    if (sal is null) return Array.Empty<EaEntitlement>();
                    var fetched = await new SdkEntitlementsService(sal).GetAsync(group, CancellationToken.None).ConfigureAwait(false);
                    KnownEntitlements.Save(account.Id, group, fetched);
                    return fetched;
                }
                catch (Exception ex)
                {
                    if (KnownEntitlements.Load(account.Id, group) is { Count: > 0 } saved)
                    {
                        reporter.Info($"[lsx] QueryEntitlements: EA unavailable ({ex.Message}); answering with the saved list.");
                        return saved;
                    }
                    reporter.Warn($"[lsx] QueryEntitlements fetch failed: {ex.Message}");
                    return Array.Empty<EaEntitlement>();
                }
            },
        };
    }

    private Func<LsxLicenseRequest, Task<string>> LicenseFetcher(
        SnowSession session, IReadOnlyCollection<GameProfile> games, IReporter reporter) => async req =>
    {
        var contentId = req.ContentId;
        try
        {
            if (string.IsNullOrEmpty(req.ContentId))
            {
                reporter.Warn("LSX RequestLicense carried no content id; cannot fetch a license.");
                return "";
            }
            var profile = games.FirstOrDefault(p => p.ContentId == req.ContentId)
                          ?? games.FirstOrDefault(p => string.Equals(GameResolver.NormalizeOffer(p.OfferId), req.ContentId, StringComparison.OrdinalIgnoreCase));
            if (profile is null && await CatalogEntryAsync(session, req.ContentId, reporter).ConfigureAwait(false) is { ContentId.Length: > 0 } entry)
                profile = ProfileFromCatalog(entry);
            contentId = profile?.ContentId is { Length: > 0 } known ? known : req.ContentId;
            var installDir = profile is not null ? locator.Locate(profile, null)?.InstallDir : null;
            var version = installDir is not null ? LicenseClient.DetectVersion(installDir) : 2u;
            var hardware = HardwareInfo.Gather();
            ActivationService.WarnUnknownHardware(hardware, version, reporter);
            var machineHash = hardware.Hash(version);

            var token = await session.GetAccessTokenAsync().ConfigureAwait(false);
            if (token is null) { reporter.Warn("No access token; cannot fetch LSX license."); return ""; }

            return await LicenseClient.RequestGameTokenAsync(
                contentId, machineHash, token, req.RequestTicket, req.TicketEngine, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            reporter.Warn($"LSX license fetch failed for {req.ContentId} (sent as {contentId}): {ex.Message}");
            return "";
        }
    };

    private static GameProfile? GameFor(IReadOnlyCollection<GameProfile> games, string contentId) =>
        games.FirstOrDefault(g => string.Equals(g.ContentId, contentId, StringComparison.OrdinalIgnoreCase))
        ?? games.FirstOrDefault(g => string.Equals(GameResolver.NormalizeOffer(g.OfferId), contentId, StringComparison.OrdinalIgnoreCase))
        ?? (GameCatalogCache.FindByOffer(contentId) is { ContentId.Length: > 0 } entry
            ? games.FirstOrDefault(g => string.Equals(g.ContentId, entry.ContentId, StringComparison.OrdinalIgnoreCase)) ?? ProfileFromCatalog(entry)
            : null);

    private static async Task<GameCatalogEntry?> CatalogEntryAsync(SnowSession session, string asked, IReporter reporter)
    {
        if (!asked.Contains('.') && !asked.Contains(':')) return null;
        if (GameCatalogCache.FindByOffer(asked) is { } saved) return saved;
        try
        {
            using var sal = await session.CreateSalAsync().ConfigureAwait(false);
            if (sal is null) return null;
            var entry = await new GameCatalog(new ContentService(sal)).ResolveAsync(asked, CancellationToken.None).ConfigureAwait(false);
            if (entry is not null && GameCatalogCache.Save(GameCatalogCache.OfferKey(asked), entry) is { } saveProblem) reporter.Warn(saveProblem);
            return entry;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or SalGraphQlException)
        {
            reporter.Warn($"[lsx] license: couldn't look up offer {asked} in EA's catalog: {ex.Message}");
            return null;
        }
    }

    private static GameProfile ProfileFromCatalog(GameCatalogEntry e) => new(
        Id: e.ContentId,
        DisplayName: e.DisplayName,
        ExecutableName: e.ExecutableName,
        RegistryKey: e.RegistryKey,
        RegistryKeyFallback: e.RegistryKey,
        RegistryValue: e.RegistryValue,
        ContentId: e.ContentId,
        PipeName: "",
        ProcessName: Path.GetFileNameWithoutExtension(e.ExecutableName));
}

internal static class KnownIdentity
{
    private static string FilePath(string accountId) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow",
        $"identity-{string.Concat(accountId.Where(char.IsLetterOrDigit))}.json");

    public static void Save(string accountId, LsxIdentity identity)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath(accountId))!);
            Snow.Core.IO.AtomicFile.WriteAllText(FilePath(accountId), System.Text.Json.JsonSerializer.Serialize(identity));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static LsxIdentity? Load(string accountId)
    {
        try
        {
            return File.Exists(FilePath(accountId)) ? System.Text.Json.JsonSerializer.Deserialize<LsxIdentity>(File.ReadAllText(FilePath(accountId))) : null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }
}

internal static class KnownEntitlements
{
    private static string FilePath(string accountId, string? group) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "entitlements",
        $"{string.Concat(accountId.Where(char.IsLetterOrDigit))}-{string.Concat((group ?? "all").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.'))}.json");

    public static void Save(string accountId, string? group, IReadOnlyList<EaEntitlement> entitlements)
    {
        if (entitlements.Count == 0) return;
        try
        {
            var path = FilePath(accountId, group);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Snow.Core.IO.AtomicFile.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(entitlements));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static IReadOnlyList<EaEntitlement>? Load(string accountId, string? group)
    {
        try
        {
            var path = FilePath(accountId, group);
            return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<List<EaEntitlement>>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }
}

public static class Connectivity
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static (DateTime At, bool Online)? _last;

    public static async Task<bool> CanReachEaAsync()
    {
        if (_last is { } last && DateTime.UtcNow - last.At < TimeSpan.FromMinutes(1)) return last.Online;
        bool online;
        try
        {
            using var response = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, "https://accounts.ea.com/")).ConfigureAwait(false);
            online = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { online = false; }
        _last = (DateTime.UtcNow, online);
        return online;
    }
}
