using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Snow.App;

public sealed record SnowRelease(Version Version, string Tag, string AssetUrl, string AssetName, string? ChecksumsUrl, string? NotesUrl,
    string? AppAssetUrl = null, string? AppAssetName = null);

public static class SelfUpdate
{
    public const string Repository = "Snow-Launcher/Snow";

    private static readonly HttpClient Http = CreateHttp();
    private static readonly System.Buffers.SearchValues<char> VersionEnd = System.Buffers.SearchValues.Create("-+ ");

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Snow-updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public static string InformationalText => InformationalVersion;

    private static string InformationalVersion =>
        typeof(SelfUpdate).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public static Version Current => ParseVersion(InformationalVersion) ?? new Version(0, 0, 0);

    public const string UpdatedItself = "Snow updated itself.";

    public static SnowRelease? Found { get; private set; }

    public static event Action<SnowRelease>? FoundNewer;

    public static void Announce(SnowRelease release)
    {
        Found = release;
        FoundNewer?.Invoke(release);
    }

    public static string CurrentText => Current.ToString(3);

    public static string InstalledPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Programs", "Snow", "snow.exe")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "snow");

    public static string InstalledAppPath =>
        Path.Combine(Path.GetDirectoryName(InstalledPath)!, OperatingSystem.IsWindows() ? "snow-app.exe" : "snow-app");

    public static bool IsPackaged => !OperatingSystem.IsWindows() && (Environment.ProcessPath ?? "").StartsWith("/usr/", StringComparison.Ordinal);

    public static string AssetName => IsPackaged ? "snow-launcher_amd64.deb" : OperatingSystem.IsWindows()
        ? $"snow-win-{Arch}.exe"
        : $"snow-{(OperatingSystem.IsMacOS() ? "osx" : "linux")}-{Arch}";

    public static string AppAssetName => OperatingSystem.IsWindows()
        ? $"snow-app-win-{Arch}.exe"
        : $"snow-app-{(OperatingSystem.IsMacOS() ? "osx" : "linux")}-{Arch}";

    private static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static Version? ParseVersion(string text)
    {
        var t = text.Trim().TrimStart('v', 'V');
        var end = t.AsSpan().IndexOfAny(VersionEnd);
        if (end >= 0) t = t[..end];
        if (!Version.TryParse(t, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static string TagFor(string informationalVersion)
    {
        var text = informationalVersion.Trim().TrimStart('v', 'V');
        var build = text.IndexOf('+', StringComparison.Ordinal);
        return "v" + (build >= 0 ? text[..build] : text);
    }

    private static bool IsPrerelease(string version) => TagFor(version).Contains('-', StringComparison.Ordinal);

    public static bool IsNewer(SnowRelease release, string informationalVersion)
    {
        var current = ParseVersion(informationalVersion) ?? new Version(0, 0, 0);
        return release.Version > current || (release.Version == current && IsPrerelease(informationalVersion) && !IsPrerelease(release.Tag));
    }

    public static async Task<SnowRelease?> CheckAsync(CancellationToken cancellationToken = default)
    {
        var latest = await LatestAsync(cancellationToken).ConfigureAwait(false);
        return latest is not null && IsNewer(latest, InformationalVersion) ? latest : null;
    }

    public static Task<SnowRelease?> LatestAsync(CancellationToken cancellationToken = default) =>
        FetchAsync($"https://api.github.com/repos/{Repository}/releases/latest", cancellationToken);

    public static Task<SnowRelease?> ThisVersionAsync(CancellationToken cancellationToken = default) =>
        FetchAsync($"https://api.github.com/repos/{Repository}/releases/tags/{TagFor(InformationalVersion)}", cancellationToken);

    private static async Task<SnowRelease?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        var source = Environment.GetEnvironmentVariable("SNOW_UPDATE_SOURCE") is { Length: > 0 } s ? s : url;
        string json;
        if (File.Exists(source)) json = await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false);
        else
        {
            using var response = await Http.GetAsync(source, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        return ParseRelease(json, AssetName, AppAssetName);
    }

    public static SnowRelease? ParseRelease(string json, string assetName, string? appAssetName = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.GetString() is not { } tag || ParseVersion(tag) is not { } version) return null;
        string? Asset(string name)
        {
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            foreach (var a in assets.EnumerateArray())
                if (a.TryGetProperty("name", out var n) && string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase) &&
                    a.TryGetProperty("browser_download_url", out var url))
                    return url.GetString();
            return null;
        }
        var appUrl = appAssetName is null ? null : Asset(appAssetName);
        return Asset(assetName) is { } assetUrl
            ? new SnowRelease(version, tag, assetUrl, assetName, Asset("SHA256SUMS"),
                root.TryGetProperty("html_url", out var html) ? html.GetString() : null,
                appUrl, appUrl is null ? null : appAssetName)
            : null;
    }

    public static string? ChecksumFor(string sums, string fileName)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && string.Equals(parts[1].TrimStart('*'), fileName, StringComparison.Ordinal) && parts[0].Length == 64)
                return parts[0].ToLowerInvariant();
        }
        return null;
    }

    public static async Task<bool> ApplyAsync(SnowRelease release, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (release.ChecksumsUrl is null) { reporter.Warn($"Snow {release.Tag} has no SHA256SUMS; not installing a file that can't be checked."); return false; }
        try
        {
            var sums = await GetTextAsync(release.ChecksumsUrl, cancellationToken).ConfigureAwait(false);
            reporter.Info($"Downloading Snow {release.Version.ToString(3)} ...");
            if (IsPackaged)
            {
                var deb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", release.AssetName);
                if (!await InstallFileAsync(release.AssetUrl, release.AssetName, sums, deb, executable: false, reporter, cancellationToken).ConfigureAwait(false)) return false;
                reporter.Info($"Snow {release.Version.ToString(3)} is downloaded ({deb}). Opening it in your software installer ...");
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", deb) { UseShellExecute = false })?.Dispose(); }
                catch (System.ComponentModel.Win32Exception) { reporter.Info($"Install it with: sudo apt install \"{deb}\""); }
                return false;
            }
            var files = new List<(string Url, string Name, string Target)> { (release.AssetUrl, release.AssetName, InstalledPath) };
            if (release.AppAssetUrl is null && File.Exists(InstalledAppPath))
                reporter.Warn($"Snow {release.Tag} has no app for this system; {InstalledAppPath} stays at {CurrentText}.");
            if (release.AppAssetUrl is { } appUrl && release.AppAssetName is { } appName) files.Add((appUrl, appName, InstalledAppPath));
            var ready = new List<(string Temp, string Target)>();
            try
            {
                foreach (var (url, name, target) in files)
                {
                    if (await DownloadCheckedAsync(url, name, sums, target, reporter, cancellationToken).ConfigureAwait(false) is not { } temp) return false;
                    ready.Add((temp, target));
                }
                foreach (var (temp, target) in ready) SwapIn(temp, target, executable: true);
            }
            finally
            {
                foreach (var (temp, _) in ready) DeleteQuietly(temp);
            }
            reporter.Info($"Snow {release.Version.ToString(3)} is installed ({Path.GetDirectoryName(InstalledPath)}).");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            reporter.Warn($"Couldn't update Snow: {ex.Message}");
            return false;
        }
    }

    public static async Task<bool> InstallAppAsync(SnowRelease release, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (release.AppAssetUrl is not { } url || release.AppAssetName is not { } name)
        {
            reporter.Warn($"Snow {release.Tag} has no app for this system.");
            return false;
        }
        if (release.ChecksumsUrl is null) { reporter.Warn($"Snow {release.Tag} has no SHA256SUMS; not installing a file that can't be checked."); return false; }
        try
        {
            var sums = await GetTextAsync(release.ChecksumsUrl, cancellationToken).ConfigureAwait(false);
            reporter.Info($"Downloading Snow's app ({release.Version.ToString(3)}) ...");
            return await InstallFileAsync(url, name, sums, InstalledAppPath, executable: true, reporter, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            reporter.Warn($"Couldn't download Snow's app: {ex.Message}");
            return false;
        }
    }

    public static async Task<bool> InstallCliAsync(SnowRelease release, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (release.ChecksumsUrl is null) { reporter.Warn($"Snow {release.Tag} has no SHA256SUMS; not installing a file that can't be checked."); return false; }
        try
        {
            var sums = await GetTextAsync(release.ChecksumsUrl, cancellationToken).ConfigureAwait(false);
            return await InstallFileAsync(release.AssetUrl, release.AssetName, sums, InstalledPath, executable: true, reporter, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            reporter.Warn($"Couldn't download Snow's command line: {ex.Message}");
            return false;
        }
    }

    public static void InstallLocalFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".snow-update-{Guid.NewGuid():N}");
        try
        {
            File.Copy(source, temp);
            SwapIn(temp, target, executable: true);
        }
        finally
        {
            DeleteQuietly(temp);
        }
    }

    private static async Task<bool> InstallFileAsync(string url, string name, string sums, string target, bool executable,
        IReporter reporter, CancellationToken cancellationToken)
    {
        if (await DownloadCheckedAsync(url, name, sums, target, reporter, cancellationToken).ConfigureAwait(false) is not { } temp) return false;
        try { SwapIn(temp, target, executable); }
        finally { DeleteQuietly(temp); }
        return true;
    }

    private static async Task<string?> DownloadCheckedAsync(string url, string name, string sums, string target,
        IReporter reporter, CancellationToken cancellationToken)
    {
        if (ChecksumFor(sums, name) is not { } expected) { reporter.Warn($"SHA256SUMS doesn't list {name}; not installing it."); return null; }
        var dir = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".snow-update-{Guid.NewGuid():N}");
        var keep = false;
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                if (File.Exists(url))
                    await using (var local = File.OpenRead(url)) await local.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                else
                {
                    using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await body.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                }
            }
            string actual;
            await using (var check = File.OpenRead(temp)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancellationToken).ConfigureAwait(false));
            if (actual != expected)
            {
                reporter.Warn($"{name} doesn't match its checksum (expected {expected[..12]}…, got {actual[..12]}…); not installing it.");
                return null;
            }
            keep = true;
            return temp;
        }
        finally
        {
            if (!keep) DeleteQuietly(temp);
        }
    }

    private static void DeleteQuietly(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void SwapIn(string temp, string target, bool executable)
    {
        if (OperatingSystem.IsWindows())
        {
            var old = target + ".old";
            try { if (File.Exists(old)) File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (File.Exists(target)) File.Move(target, old, overwrite: true);
            File.Move(temp, target);
            return;
        }
        if (executable)
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                       UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.Move(temp, target, overwrite: true);
    }

    private static async Task<string> GetTextAsync(string url, CancellationToken cancellationToken) =>
        File.Exists(url) ? await File.ReadAllTextAsync(url, cancellationToken).ConfigureAwait(false)
            : await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
}
