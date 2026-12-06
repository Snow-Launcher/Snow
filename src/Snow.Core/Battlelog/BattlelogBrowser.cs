using System.Diagnostics;

namespace Snow.Core.Battlelog;

public static class BattlelogBrowser
{
    private const string FirefoxUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0";
    private const string ChromeUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
    private static readonly string[] Firefoxes = { "firefox", "firefox-esr" };
    private static readonly string[] Chromiums = { "chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "brave-browser" };

    public static string FirefoxPrefs() => string.Join('\n', new[]
    {
        Pref("general.useragent.override", FirefoxUserAgent),
        Pref("general.platform.override", "Win32"),
        Pref("general.oscpu.override", "Windows NT 10.0; Win64; x64"),
        Pref("general.appversion.override", "5.0 (Windows)"),
        "user_pref(\"browser.shell.checkDefaultBrowser\", false);",
        "user_pref(\"browser.aboutwelcome.enabled\", false);",
        "user_pref(\"trailhead.firstrun.didSeeAboutWelcome\", true);",
        Pref("browser.startup.homepage_override.mstone", "ignore"),
        Pref("datareporting.policy.firstRunURL", ""),
    }) + "\n";

    private static string Pref(string name, string value) => $"user_pref(\"{name}\", \"{value.Replace("\"", "\\\"")}\");";

    public static string Open(string url)
    {
        if (!OperatingSystem.IsLinux())
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return "the default browser";
        }

        if (FindOnPath(Firefoxes) is { } firefox)
        {
            var profile = FirefoxProfileDir(firefox);
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "user.js"), FirefoxPrefs());
            Detach(firefox, "--profile", profile, url);
            return $"Firefox (Snow's Battlelog profile, {profile})";
        }

        if (FindOnPath(Chromiums) is { } chromium)
        {
            var dataDir = Path.Combine(SnowData, "battlelog-browser-chromium");
            Directory.CreateDirectory(dataDir);
            Detach(chromium, $"--user-data-dir={dataDir}", $"--user-agent={ChromeUserAgent}", url);
            return $"{Path.GetFileName(chromium)} (Snow's Battlelog profile, {dataDir})";
        }

        throw new InvalidOperationException(
            "No Firefox or Chromium found. Install one, or run `snow battlelog --print` and open the address in a browser that reports Windows.");
    }

    public static async Task<string> OpenSignedInAsync(string url, Func<CancellationToken, Task<string?>> getToken, CancellationToken cancellationToken = default)
    {
        if (SignInTarget(url) is { } target && await getToken(cancellationToken).ConfigureAwait(false) is { } token)
        {
            try
            {
                return Open(await BattlelogSession.BrowserSignInUrlAsync(token, target.Section, cancellationToken, target.Path).ConfigureAwait(false));
            }
            catch (HttpRequestException) { }
        }
        return Open(url);
    }

    public static (string Section, string Path)? SignInTarget(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && string.Equals(u.Host, new Uri(BattlelogSession.Host).Host, StringComparison.OrdinalIgnoreCase) &&
        u.Segments.Length > 1 && u.Segments[1].TrimEnd('/') is "bf3" or "bf4" or "bfh" or "mohw" && u.Segments[1].TrimEnd('/') is var section
            ? (section, u.PathAndQuery)
            : null;

    private static string SnowData => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow");

    private static string FirefoxProfileDir(string firefox)
    {
        var real = new FileInfo(firefox).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? firefox;
        return real.StartsWith("/snap/", StringComparison.Ordinal) || firefox.StartsWith("/snap/", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "snap", "firefox", "common", "snow-battlelog")
            : Path.Combine(SnowData, "battlelog-browser");
    }

    private static string? FindOnPath(string[] names)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        foreach (var name in names)
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static void Detach(string program, params string[] args)
    {
        var start = new ProcessStartInfo("sh") { UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("exec setsid -f \"$0\" \"$@\" </dev/null >/dev/null 2>&1");
        start.ArgumentList.Add(program);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {program}.");
        process.WaitForExit();
    }
}
