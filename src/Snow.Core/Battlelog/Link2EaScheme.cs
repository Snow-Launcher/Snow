using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Snow.Core.Battlelog;

public static partial class Link2EaScheme
{
    public const string Scheme = "link2ea";

    public const string SteamScheme = "steam2ea";

    private static readonly string[] Schemes = [Scheme, SteamScheme];

    private static string UserClassKey(string scheme) => @"Software\Classes\" + scheme;

    public static bool IsLink(string arg) => Schemes.Any(s => arg.StartsWith(s + ":", StringComparison.OrdinalIgnoreCase));

    public static string? SteamAppId(string link) => SteamAppIdPattern().Match(link) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^(?:link2ea|steam2ea):/*launchgame/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SteamAppIdPattern();

    public static bool IsTaken => !OperatingSystem.IsWindows() || Schemes.All(HasRunnableHandlerWindows);

    public static bool IsTakenBy(string exePath)
    {
        if (!OperatingSystem.IsWindows()) return true;
        if (!File.Exists(exePath)) return false;
        foreach (var scheme in Schemes)
            if (!SamePath(RegisteredExeWindows(scheme), exePath)) return false;
        return true;
    }

    internal static string Command(string exePath) => $"\"{exePath}\" \"%1\"";

    internal static string? CommandExe(string? command)
    {
        var text = command?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? text : text[..space];
    }

    internal static bool IsSnowCommand(string? command) => command?.Contains("snow", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool SamePath(string? registered, string exePath) =>
        registered is not null && string.Equals(registered, exePath, StringComparison.OrdinalIgnoreCase);

    public static void Take(string exePath)
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var scheme in Schemes) TakeWindows(scheme, exePath);
    }

    public static bool ClaimUnhandled(string exePath)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(exePath)) return false;
        var unhandled = Unhandled(AnyCommandWindows, File.Exists);
        foreach (var scheme in unhandled) TakeWindows(scheme, exePath);
        return unhandled.Count > 0;
    }

    internal static IReadOnlyList<string> Unhandled(Func<string, string?> command, Func<string, bool> exists) =>
        Schemes.Where(s => CommandExe(command(s)) is not { } exe || !exists(exe)).ToList();

    public static bool Release()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var released = false;
        using var classes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
        foreach (var scheme in Schemes.Where(IsOursWindows))
        {
            classes?.DeleteSubKeyTree(scheme, throwOnMissingSubKey: false);
            released = true;
        }
        return released;
    }

    [SupportedOSPlatform("windows")]
    private static bool IsOursWindows(string scheme) => IsSnowCommand(CommandWindows(scheme));

    [SupportedOSPlatform("windows")]
    private static bool HasRunnableHandlerWindows(string scheme) => RegisteredExeWindows(scheme) is { } exe && File.Exists(exe);

    [SupportedOSPlatform("windows")]
    private static string? RegisteredExeWindows(string scheme) =>
        CommandWindows(scheme) is { } command && IsSnowCommand(command) ? CommandExe(command) : null;

    [SupportedOSPlatform("windows")]
    private static string? CommandWindows(string scheme)
    {
        using var command = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(UserClassKey(scheme) + @"\shell\open\command");
        return command?.GetValue(null) as string;
    }

    [SupportedOSPlatform("windows")]
    private static string? AnyCommandWindows(string scheme)
    {
        using var command = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(scheme + @"\shell\open\command");
        return command?.GetValue(null) as string;
    }

    [SupportedOSPlatform("windows")]
    private static void TakeWindows(string scheme, string exePath)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UserClassKey(scheme));
        key.SetValue(null, $"URL:{scheme} Protocol (Snow)");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, Command(exePath));
    }
}
