namespace Snow.Core.Game;

public sealed record GameStatus(DateTimeOffset At, string? State, string? ErrorCode, string? Error)
{
    public const string Connecting = "State_Connecting";
    public const string WaitForLevel = "State_WaitForLevel";
    public const string GameLoading = "State_GameLoading";
    public const string Game = "State_Game";

    private const int NumbersBeforeReason = 3;
    private const int LongestReason = 300;

    public bool IsLoading => State is GameLoading or WaitForLevel;

    public bool IsPlaying => State == Game;

    public bool IsRemoval => ErrorCode is not null && Removes(ErrorCode);

    public bool IsLostConnection => ErrorCode is not null && !Removes(ErrorCode) && ErrorCode != "ERR_DISCONNECT_GROUPLEFT"
        && (ErrorCode.StartsWith("ERR_DISCONNECT", StringComparison.Ordinal) || ErrorCode.StartsWith("ERR_SERVERCONNECT", StringComparison.Ordinal));

    public bool IsClosedByPlayer => ErrorCode == "ERR_DISCONNECT_GAME_DISCONNECTEDBYCLIENT";

    public bool IsMatchmaking => State is "State_MatchmakeCoOp" or "State_Matchmaking";

    public static GameStatus? Parse(string detail, DateTimeOffset at)
    {
        var colon = detail.IndexOf(" : ", StringComparison.Ordinal);
        if (colon < 0) return null;
        var key = detail[..colon];
        var words = detail[(colon + 3)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        return key switch
        {
            "StateChanged" when words[0].StartsWith("State_", StringComparison.Ordinal) => new GameStatus(at, words[0], null, null),
            "Alert" when words[0].StartsWith("ERR_", StringComparison.Ordinal) => new GameStatus(at, null, words[0], WithReason(words)),
            _ => null,
        };
    }

    private static bool Removes(string code) =>
        code.Contains("KICKED", StringComparison.Ordinal) || code.Contains("BANNED", StringComparison.Ordinal)
        || code is "ERR_DISCONNECT_GAME_TEAMKILLS" or "ERR_DISCONNECT_GAME_INTERACTIVITYTIMEOUT";

    private static string WithReason(string[] words)
    {
        var what = Describe(words[0]);
        var numbers = words.Skip(1).Take(NumbersBeforeReason).TakeWhile(w => int.TryParse(w, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)).Count();
        if (!Removes(words[0]) && numbers < NumbersBeforeReason) return what;
        var text = Uri.UnescapeDataString(string.Join(' ', words.Skip(1 + numbers)));
        var reason = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (!reason.Any(char.IsLetter)) return what;
        return $"{what} Reason: {(reason.Length > LongestReason ? reason[..LongestReason] + "…" : reason)}";
    }

    public static string Describe(string code) => code switch
    {
        "ERR_DISCONNECT_GAME_WRONGPASSWORD" => "Wrong server password.",
        "ERR_SERVERCONNECT_SERVERFULL" or "ERR_DISCONNECT_GAMEFULL" or "ERR_DISCONNECT_GAME_SERVERFULL" => "The server is full.",
        "ERR_SERVERCONNECT_INVALIDGAME" or "ERR_SERVERCONNECT_NOSERVERFOUND" or "ERR_DISCONNECT_GAMENOTFOUND" => "The server isn't there anymore.",
        "ERR_SERVERCONNECT_INVALIDGAMESTATE" => "The server is changing maps. Try again in a moment.",
        "ERR_SERVERCONNECT_TIMEOUT" or "ERR_DISCONNECT_GAME_TIMEDOUT" => "The connection to the server timed out.",
        "ERR_SERVERCONNECT_WRONG_VERSION" or "ERR_DISCONNECT_GAME_WRONGPROTOCOLVERSION" or "ERR_DISCONNECT_GAME_WRONGTITLEVERSION" =>
            "The game and the server are on different versions.",
        "ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER" => "PunkBuster kicked you from the server.",
        "ERR_DISCONNECT_GAME_KICKEDVIAFAIRFIGHT" => "FairFight kicked you from the server.",
        "ERR_DISCONNECT_GAME_KICKEDBYADMIN" => "An admin kicked you from the server.",
        "ERR_DISCONNECT_GAME_KICKEDFROMQUEUE" => "You were removed from the server's queue.",
        "ERR_DISCONNECT_GAME_KICKEDOUTSERVERFULL" => "You were kicked because the server is full.",
        "ERR_DISCONNECT_GAME_TEAMKILLS" => "You were kicked for killing teammates.",
        "ERR_DISCONNECT_GAME_INTERACTIVITYTIMEOUT" => "You were kicked for being idle.",
        "ERR_DISCONNECT_GAME_KICKED" or "ERR_DISCONNECT_GAME_KICKEDOUT" or "ERR_SERVER_KICKED" => "You were kicked from the server.",
        "ERR_DISCONNECT_KICKEDWITHBAN" or "ERR_DISCONNECT_GAME_KICKEDWITHBAN" or "ERR_DISCONNECT_GAME_BANNED" or "ERR_SERVERCONNECT_BANNED" => "You're banned from this server.",
        "ERR_DISCONNECT_GAME_KICKEDOUTRANKTOOHIGH" => "Your rank is too high for this server.",
        "ERR_DISCONNECT_GAME_RANKRESTRICTED" => "Your rank doesn't fit this server's limits.",
        "ERR_DISCONNECT_GAME_MISSINGCONTENT" => "You're missing a DLC this server needs.",
        "ERR_DISCONNECT_GAMENOTJOINABLE" => "The server can't be joined right now.",
        "ERR_DISCONNECT_JOINFROMQUEUEFAILED" => "Joining from the queue failed.",
        "ERR_DISCONNECT_RESERVATIONTIMEOUT" => "Your reserved spot timed out.",
        "ERR_DISCONNECT_GAMEENDED" or "ERR_DISCONNECT_GAMEDESTROYED" => "The server ended the round.",
        "ERR_DISCONNECT_GAME_DISCONNECTEDBYCLIENT" => "The connection was closed. Check that UDP port 3659 is open.",
        "ERR_DISCONNECT_CONNECTIONLOST" or "ERR_DISCONNECT_GAME_CONNECTFAILED" or "ERR_DISCONNECT_GAME_GENERICERROR" =>
            "The connection to the server was lost.",
        "ERR_DISCONNECT_BACKENDSERVERCONNLOST" => "The game lost its connection to EA.",
        "ERR_LOGIN_INVALIDTOKEN" or "ERR_LOGIN_EXPIREDTOKEN" or "ERR_LOGIN_MISSING_TFA_AUTH" => "The game's sign-in expired. Sign in to Snow again.",
        "ERR_LOGIN_MISSING_ONLINE_ACCESS" => "This account isn't allowed to play this game online.",
        "ERR_LOGIN_ACCOUNTBANNED" or "ERR_LOGIN_PERSONABANNED" => "This account is banned from playing this game online.",
        "ERR_LOGIN_TOOMANYLOGINS" => "This account is signed in in too many places.",
        "ERR_MATCHMAKE_FAILED" => "No co-op match was found. Try again, or pick \"Any mission\" or another difficulty.",
        _ when code.StartsWith("ERR_DISCONNECT_GAME_KICKED", StringComparison.Ordinal) => $"You were kicked from the server ({code}).",
        _ when code.StartsWith("ERR_MATCHMAKE", StringComparison.Ordinal) => $"Co-op matchmaking failed ({code}).",
        _ when code.StartsWith("ERR_LOGIN", StringComparison.Ordinal) => $"The game couldn't sign in to EA ({code}).",
        _ when code.StartsWith("ERR_SERVERCONNECT", StringComparison.Ordinal) => $"The game couldn't join the server ({code}).",
        _ => $"The game left the server ({code}).",
    };
}
