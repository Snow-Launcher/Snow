namespace Snow.LocalServer.Battlelog;

public enum GamePresenceKind
{
    Unknown,
    Menu,
    InLevel,
}

public sealed record WineGameSignals(
    DateTime AliveSince,
    bool Multiplayer,
    DateTime? SdkConnectedAt = null,
    DateTime? LoggedInAt = null,
    DateTime? OnServerAt = null,
    DateTime? InLevelAt = null,
    DateTime? LeftLevelAt = null);

public static class WineGameStates
{
    public const string Starting = "State_Starting";
    public const string NotLoggedIn = "State_NotLoggedIn";
    public const string Ready = "State_Ready";
    public const string Connecting = "State_Connecting";
    public const string GameLoading = "State_GameLoading";
    public const string Game = "State_Game";
    public const string GameLeaving = "State_GameLeaving";

    public static readonly TimeSpan SdkFallback = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan LoginFallback = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan LoadingWithoutPresence = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan LoadingAtMost = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan OfflineLoadingFor = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan LeavingFor = TimeSpan.FromSeconds(3);

    private static readonly string[] MenuWords = ["menu", "menü", "menú", "меню"];

    public static GamePresenceKind Classify(string? richPresence)
    {
        var rich = richPresence?.Trim() ?? "";
        if (rich.Length == 0) return GamePresenceKind.Unknown;
        if (MenuWords.Any(w => rich.Contains(w, StringComparison.OrdinalIgnoreCase))) return GamePresenceKind.Menu;
        return GamePresenceKind.InLevel;
    }

    public static string Step(WineGameSignals s, DateTime now)
    {
        if (s.LeftLevelAt is { } left) return now - left < LeavingFor ? GameLeaving : Ready;
        if (s.InLevelAt is not null) return Game;

        var presenceSeen = s.LoggedInAt is not null;
        if (s.OnServerAt is { } on)
            return now - on < (presenceSeen ? LoadingAtMost : LoadingWithoutPresence) ? GameLoading : Game;

        var sdkAt = s.SdkConnectedAt ?? s.AliveSince + SdkFallback;
        if (now < sdkAt) return Starting;
        var loginAt = s.LoggedInAt ?? sdkAt + LoginFallback;
        if (now < loginAt) return NotLoggedIn;
        if (s.Multiplayer) return Connecting;
        return now - loginAt < OfflineLoadingFor ? GameLoading : Game;
    }
}
