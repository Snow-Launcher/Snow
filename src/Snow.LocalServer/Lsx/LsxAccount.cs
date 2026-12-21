using Snow.Core.Ea;

namespace Snow.LocalServer.Lsx;

public sealed record LsxAccount
{
    public string UserId { get; init; } = "";

    public Func<Task<LsxIdentity>>? GetIdentityAsync { get; init; }

    public Func<Task<bool>>? IsOnlineAsync { get; init; }
    public string PersonaId { get; init; } = "";
    public string PlayerName { get; init; } = "Player";

    public Func<Task<string>> GetAuthTokenAsync { get; init; } = () => Task.FromResult(string.Empty);

    public Func<string, Task<string>> GetAuthCodeAsync { get; init; } = _ => Task.FromResult(string.Empty);

    public Func<LsxLicenseRequest, Task<string>> GetLicenseAsync { get; init; } = _ => Task.FromResult(string.Empty);

    public Func<string?, Task<IReadOnlyList<EaEntitlement>>> GetEntitlementsAsync { get; init; } =
        _ => Task.FromResult<IReadOnlyList<EaEntitlement>>(Array.Empty<EaEntitlement>());

    public Action<LsxPresence>? OnSetPresence { get; init; }

    public Action<string>? OnGameConnected { get; init; }

    public Action<string>? OnGameDisconnected { get; init; }

    public Func<LsxPresence>? GetOwnPresence { get; init; }

    public Func<Task<IReadOnlyList<LsxFriend>>>? GetFriendsAsync { get; init; }

    public Func<string, int, int, Task<string?>>? GetImagePathAsync { get; init; }

    public Func<string, IReadOnlyCollection<string>, Task<IReadOnlyList<LsxOffer>>>? GetOffersAsync { get; init; }

    public Func<string, string>? GetLanguage { get; init; }

    public Func<string, LsxGameInfo?>? GetGameInfo { get; init; }

    public Func<LsxStartGame, Task<string?>>? StartGameAsync { get; init; }
}

public sealed record LsxStartGame(string GameId, string MultiplayerId, string CommandLine);

public sealed record LsxGameInfo(string DisplayName, string? InstalledVersion, IReadOnlyList<string> Languages);

public sealed record LsxOffer(
    string OfferId, string Name, string? Type, string? Description, bool Owned, bool CanPurchase, bool Hidden, string? PlayableDate,
    string Price, string OriginalPrice, string? LocalizedPrice, string? LocalizedOriginalPrice, string? Currency, bool Discounted);

public sealed record LsxIdentity(string UserId, string Country);

public sealed record LsxPresence(string Presence, string? RichPresence = null, string? GamePresence = null,
    string? SessionId = null, string? Title = null, string? TitleId = null);

public sealed record LsxFriend(string UserId, string PersonaId, string Persona, LsxPresence Presence);

public sealed record LsxLicenseRequest(string ContentId, string RequestTicket, string TicketEngine);
