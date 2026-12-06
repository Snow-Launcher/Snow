using System.Runtime.Versioning;
using Snow.Core.Platform;
using System.Text.RegularExpressions;

namespace Snow.Core.Battlelog;

public enum SnowAction { Join, Launch }

public sealed record SnowLink(string GameAlias, SnowAction Action, string? ServerGuid, string? Password, string Role, string? SquadPersonaId = null)
{
    private static readonly Regex GuidPattern = new(
        "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|\\b[0-9a-fA-F]{32}\\b");
    private static readonly string[] GameAliases = { "bf3", "bf4", "bfh", "bfv", "vu" };
    private static readonly char[] TokenSeparators = { '/', ':' };

    public static SnowLink Parse(string link)
    {
        var q = link.IndexOf('?');
        var body = q >= 0 ? link[..q] : link;
        var tokens = body.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries);

        string? game = null;
        SnowAction? action = null;
        string? guid = null;
        foreach (var raw in tokens)
        {
            var t = raw.ToLowerInvariant();
            if (Array.IndexOf(GameAliases, t) >= 0) game ??= t;
            else if (t == "join") action ??= SnowAction.Join;
            else if (t == "launch") action ??= SnowAction.Launch;
            else if (GuidPattern.IsMatch(t)) guid ??= GuidPattern.Match(t).Value.ToLowerInvariant();
        }

        if (game is null)
            throw new InvalidOperationException($"No game (bf3/bf4/bfh/bfv/vu) in the link: {link}");

        var act = action ?? (guid is not null ? SnowAction.Join : SnowAction.Launch);
        if (game == "bfv" && act == SnowAction.Join)
            throw new InvalidOperationException("Snow can't join Battlefield V servers from a link; snow://bfv only starts the game.");

        string? pw = null;
        string? squad = null;
        var role = "soldier";
        if (q >= 0)
        {
            foreach (var pair in link[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                var val = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
                if (kv[0].Equals("pw", StringComparison.OrdinalIgnoreCase)) pw = val;
                else if (kv[0].Equals("role", StringComparison.OrdinalIgnoreCase) && val.Length > 0) role = val;
                else if (kv[0].Equals("squad", StringComparison.OrdinalIgnoreCase) && val.Length > 0 && val.All(char.IsAsciiDigit)) squad = val;
            }
        }
        return new SnowLink(game, act, guid, pw, role, squad);
    }
}

public static class SnowScheme
{
    public const string Scheme = "snow";

    public static bool IsLink(string arg) =>
        arg.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase);

    public static SchemeRegistration Register(string exePath)
    {
        if (OperatingSystem.IsWindows()) RegisterWindows(exePath);
        else if (OperatingSystem.IsLinux()) return RegisterLinux(exePath);
        return SchemeRegistration.Done(Scheme);
    }

    public static bool Unregister()
    {
        if (OperatingSystem.IsWindows())
        {
            using var classes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
            if (classes?.OpenSubKey(Scheme) is null) return false;
            classes.DeleteSubKeyTree(Scheme);
            return true;
        }
        return OperatingSystem.IsLinux() && LinuxUrlHandler.Remove("snow.desktop", Scheme);
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows(string exePath)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
        key.SetValue(null, "URL:Snow Protocol");
        key.SetValue("URL Protocol", "");
        using var icon = key.CreateSubKey("DefaultIcon");
        icon.SetValue(null, $"\"{exePath}\",0");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, $"\"{exePath}\" \"%1\"");
    }

    [SupportedOSPlatform("linux")]
    private static SchemeRegistration RegisterLinux(string exePath) =>
        LinuxUrlHandler.Register("snow.desktop", "Snow", exePath, Scheme);
}
