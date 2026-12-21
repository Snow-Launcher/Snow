using System.Text;
using System.Text.RegularExpressions;

namespace Snow.Core.Game;

public static partial class LauncherJoinArgs
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "gameId", "gameMode", "role", "asSpectator", "parentSessinId", "parentSessionId", "joinWithParty", "serverPassword",
    };

    public static string For(string gameId, bool spectate, string? password = null) =>
        $"-gameId \"{gameId}\" -gameMode \"MP\" -role \"{(spectate ? "spectator" : "soldier")}\" -asSpectator \"{(spectate ? "true" : "false")}\" -joinWithParty \"false\""
        + (string.IsNullOrEmpty(password) ? "" : $" -serverPassword \"{password}\"");

    public static bool IsPassablePassword(string password) => PassablePassword().IsMatch(password);

    public static bool IsGameId(string? id) => id is { Length: > 0 and < 21 } && id.All(char.IsAsciiDigit);

    public static (string? Args, string? Problem) Clean(string? commandLine)
    {
        var text = commandLine?.Trim() ?? "";
        var built = new StringBuilder();
        string? gameId = null;
        var at = 0;
        while (at < text.Length)
        {
            var m = Flag().Match(text, at);
            if (!m.Success || m.Index != at) return (null, $"it doesn't read as flags from \"{Shorten(text[at..])}\"");
            var name = m.Groups[1].Value;
            if (!Allowed.Contains(name)) return (null, $"Snow doesn't pass on -{Shorten(name)}");
            if (name.Equals("gameId", StringComparison.OrdinalIgnoreCase)) gameId = m.Groups[2].Value;
            if (built.Length > 0) built.Append(' ');
            built.Append('-').Append(name);
            if (m.Groups[2].Success) built.Append(" \"").Append(m.Groups[2].Value).Append('"');
            at = m.Index + m.Length;
        }
        return IsGameId(gameId) ? (built.ToString(), null) : (null, "it names no server");
    }

    private static string Shorten(string text) => text.Length > 40 ? text[..40] + "..." : text;

    [GeneratedRegex(@"\s*-([A-Za-z]{1,32})(?:\s+""([A-Za-z0-9_.-]{0,64})"")?(?=\s|$)")]
    private static partial Regex Flag();

    [GeneratedRegex(@"^[!#-,.-~]{1,64}$")]
    private static partial Regex PassablePassword();
}
