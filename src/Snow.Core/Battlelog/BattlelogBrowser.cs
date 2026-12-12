using System.Diagnostics;

namespace Snow.Core.Battlelog;

public static class BattlelogBrowser
{
    private const string FirefoxUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0";
    private const string ChromeUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
    private static readonly string[] Firefoxes = { "firefox", "firefox-esr" };
    private static readonly string[] Chromiums = { "chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "brave-browser", "brave",
        "helium-browser", "helium", "vivaldi-stable", "vivaldi", "microsoft-edge-stable", "microsoft-edge", "ungoogled-chromium", "thorium-browser" };
    private static readonly string[] ChromiumWords = { "chromium", "chrome", "brave", "helium", "vivaldi", "microsoft-edge", "thorium" };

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

        if ((FindOnPath(Chromiums) ?? DefaultChromium()) is { } chromium)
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

    private static string? DefaultChromium()
    {
        try
        {
            var ask = new ProcessStartInfo("xdg-settings") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            ask.ArgumentList.Add("get");
            ask.ArgumentList.Add("default-web-browser");
            using var process = Process.Start(ask);
            if (process is null) return null;
            var id = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            if (id.Length == 0 || id.Contains('/')) return null;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dataDirs = (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } set ? set : "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries);
            var own = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dataHome ? dataHome : Path.Combine(home, ".local", "share");
            var entry = dataDirs.Prepend(own).Select(d => Path.Combine(d, "applications", id)).FirstOrDefault(File.Exists);
            if (entry is null || ChromiumProgram(File.ReadAllText(entry)) is not { } program) return null;
            return program.StartsWith('/') ? (File.Exists(program) ? program : null) : FindOnPath([program]);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    public static string? ChromiumProgram(string desktopEntry)
    {
        var exec = desktopEntry.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Exec=", StringComparison.Ordinal))?[5..].Trim();
        if (string.IsNullOrEmpty(exec)) return null;
        var end = exec[0] == '"' ? exec.IndexOf('"', 1) : exec.IndexOf(' ', StringComparison.Ordinal);
        var program = exec[0] == '"' ? (end > 0 ? exec[1..end] : "") : end > 0 ? exec[..end] : exec;
        return ChromiumWords.Any(w => Path.GetFileName(program).Contains(w, StringComparison.OrdinalIgnoreCase)) ? program : null;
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
