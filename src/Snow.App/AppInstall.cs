using System.Diagnostics;
using Snow.Core.Battlelog;

namespace Snow.App;

public static class AppInstall
{
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool Needed(string? runningApp)
    {
        if (runningApp is null || SelfUpdate.IsPackaged || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux())) return false;
        var dir = Path.GetDirectoryName(runningApp)!;
        if (File.Exists(Path.Combine(dir, "snow-app.dll"))) return false;
        if (string.Equals(Path.GetFullPath(runningApp), SelfUpdate.InstalledAppPath, PathComparison)) return !File.Exists(SelfUpdate.InstalledPath);
        return !File.Exists(SelfUpdate.InstalledAppPath) || IsOlderThanThis(SelfUpdate.InstalledAppPath);
    }

    public static async Task<bool> InstallAsync(string runningApp, IReporter reporter, CancellationToken cancellationToken = default)
    {
        var target = SelfUpdate.InstalledAppPath;
        if (!string.Equals(Path.GetFullPath(runningApp), target, PathComparison))
        {
            try { SelfUpdate.InstallLocalFile(runningApp, target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                reporter.Warn($"Snow couldn't install itself to {Path.GetDirectoryName(target)} ({ex.Message}); it runs from here this time.");
                return false;
            }
        }
        if (!File.Exists(SelfUpdate.InstalledPath) || IsOlderThanThis(SelfUpdate.InstalledPath))
        {
            try
            {
                if (await SelfUpdate.ThisVersionAsync(cancellationToken).ConfigureAwait(false) is { } release)
                    await SelfUpdate.InstallCliAsync(release, reporter, cancellationToken).ConfigureAwait(false);
                else reporter.Warn($"Snow {SelfUpdate.CurrentText} has no release to take the command line from; the app works without it.");
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
            {
                reporter.Warn($"Couldn't download Snow's command line ({ex.Message}); the app works without it.");
            }
        }
        var handler = File.Exists(SelfUpdate.InstalledPath) ? SelfUpdate.InstalledPath : target;
        if (SnowScheme.Register(handler).Problem is { } problem) reporter.Warn(problem);
        MenuEntry.Create(handler);
        EnsureOnPath(reporter);
        reporter.Info($"Snow is installed in {Path.GetDirectoryName(target)}. Start it from your app menu from now on.");
        return true;
    }

    public static void EnsureOnPath(IReporter reporter)
    {
        if (!OperatingSystem.IsWindows() || SelfUpdate.IsPackaged || !File.Exists(SelfUpdate.InstalledPath)) return;
        var dir = Path.GetDirectoryName(SelfUpdate.InstalledPath)!;
        try { UserPath.Add(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            reporter.Warn($"Snow couldn't add {dir} to your PATH ({ex.Message}); in a terminal, run it as {SelfUpdate.InstalledPath}.");
        }
    }

    private static bool IsOlderThanThis(string installed)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var version = FileVersionInfo.GetVersionInfo(installed).ProductVersion;
        if (version is null || SelfUpdate.ParseVersion(version) is not { } theirs) return true;
        return theirs < SelfUpdate.Current || (theirs == SelfUpdate.Current && IsPrerelease(version) && !IsPrerelease(SelfUpdate.InformationalText));
    }

    private static bool IsPrerelease(string version) => version.Split('+')[0].Contains('-', StringComparison.Ordinal);
}
