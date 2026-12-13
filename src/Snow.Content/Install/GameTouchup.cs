using System.Diagnostics;
using System.Xml.Linq;
using Snow.Core.Game;

namespace Snow.Content.Install;

public static class GameTouchup
{
    private const string ManifestRelativePath = "__Installer/installerdata.xml";

    public static TouchupCommand? Resolve(string installDir, string locale, string manifest = ManifestRelativePath)
    {
        var manifestPath = Snow.Core.Platform.HostPath.Combine(installDir, manifest);
        if (!File.Exists(manifestPath)) return null;
        return Resolve(installDir, locale, InstallerManifest.Parse(XDocument.Load(manifestPath)));
    }

    public static TouchupCommand? Resolve(string installDir, string locale, InstallerManifest manifest) =>
        Resolve(installDir, locale, manifest,
            Snow.Core.Platform.Wine.IsNeeded ? Snow.Core.Platform.Wine.ToWindowsPath(installDir) : installDir);

    internal static TouchupCommand? Resolve(string installDir, string locale, InstallerManifest manifest, string installLocation)
    {
        if (manifest.Touchup is not { } touchup) return null;
        var exePath = Path.GetFullPath(Snow.Core.Platform.HostPath.Combine(installDir, touchup.FilePath));
        var args = touchup.Parameters
            .Replace("{installLocation}", installLocation.TrimEnd('\\', '/'), StringComparison.Ordinal)
            .Replace("{locale}", locale, StringComparison.Ordinal);
        return new TouchupCommand(exePath, args);
    }

    public static async Task<int> RunAsync(string installDir, string locale, CancellationToken cancellationToken,
        string manifest = ManifestRelativePath, Action<string>? onStep = null,
        TimeSpan? stallTimeout = null, TimeSpan? overallTimeout = null)
    {
        var command = Resolve(installDir, locale, manifest)
            ?? throw new FileNotFoundException($"No touchup declared in {manifest}.");
        if (!File.Exists(command.ExecutablePath))
        {
            throw new FileNotFoundException($"Touchup executable not found: {command.ExecutablePath}");
        }

        var startInfo = Snow.Core.Platform.Wine.IsNeeded
            ? WineStartInfo(command)
            : new ProcessStartInfo
            {
                FileName = command.ExecutablePath,
                Arguments = command.Arguments,
                WorkingDirectory = Path.GetDirectoryName(command.ExecutablePath)!,
                UseShellExecute = true,
                Verb = "runas",
            };

        var log = Path.Combine(Path.GetDirectoryName(command.ExecutablePath)!, "InstallLog.txt");
        var started = DateTime.UtcNow;
        var lastChange = started;
        var seen = LogLines(log).Count;
        string? lastStep = null;
        var stall = stallTimeout ?? TimeSpan.FromMinutes(10);
        var overall = overallTimeout ?? TimeSpan.FromMinutes(60);

        RefuseWhileAnotherIsRunning(command);
        using var process = (Snow.Core.Platform.Wine.IsNeeded ? Snow.Core.Platform.Wine.StartQuietly(startInfo) : StartElevated(startInfo))
            ?? throw new InvalidOperationException("Failed to start the touchup process.");
        var exited = process.WaitForExitAsync(cancellationToken);
        while (!exited.IsCompleted)
        {
            await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var lines = LogLines(log);
            if (lines.Count < seen) seen = 0;
            if (lines.Count > seen)
            {
                lastChange = DateTime.UtcNow;
                foreach (var line in lines.Skip(seen))
                    if (Step(line) is { } step) { lastStep = step; onStep?.Invoke(step); }
                seen = lines.Count;
            }

            var now = DateTime.UtcNow;
            if (!exited.IsCompleted && (now - lastChange > stall || now - started > overall))
            {
                var reason = now - started > overall
                    ? $"The installer step was still running after {overall.TotalMinutes:0} minutes{(lastStep is null ? "" : $" (last: {lastStep})")}"
                    : $"The installer step stopped making progress{(lastStep is null ? "" : $" at: {lastStep}")} for {stall.TotalMinutes:0} minutes";
                if (!TryEnd(process))
                    throw new TouchupStillRunningException(process.Id,
                        $"{reason}, and Snow is not allowed to stop it (it runs elevated). It is still running as process {process.Id}; end it, or let it finish, before trying again.");
                throw new TouchupStuckException(reason + "; it was stopped.");
            }
        }
        await exited.ConfigureAwait(false);
        return process.ExitCode;
    }

    private const int PermissionNotGiven = 1223;

    private static Process? StartElevated(ProcessStartInfo startInfo)
    {
        try { return Process.Start(startInfo); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == PermissionNotGiven) { throw new TouchupDeclinedException(); }
    }

    private static bool TryEnd(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (AggregateException)
        {
        }
        return process.WaitForExit(TimeSpan.FromSeconds(30));
    }

    private static void RefuseWhileAnotherIsRunning(TouchupCommand command)
    {
        if (Snow.Core.Platform.Wine.IsNeeded) return;
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(command.ExecutablePath));
        try
        {
            var other = running.FirstOrDefault(IsRunning);
            if (other is not null)
                throw new TouchupStillRunningException(other.Id,
                    $"An earlier installer step ({Path.GetFileName(command.ExecutablePath)}) is still running as process {other.Id}; end it, or let it finish, before trying again.");
        }
        finally
        {
            foreach (var p in running) p.Dispose();
        }
    }

    private static bool IsRunning(Process process)
    {
        try
        {
            return !process.HasExited;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static List<string> LogLines(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd().Replace("\r", "").Split('\n').ToList();
        }
        catch (IOException) { return new List<string>(); }
        catch (UnauthorizedAccessException) { return new List<string>(); }
    }

    public static string? Step(string line)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"^\d{2}:\d{2}:\d{2}\s+", "");
        return System.Text.RegularExpressions.Regex.IsMatch(text,
                   @"^(Installing |Started .*Install Phase|Successfully installed|Failed|Error|Installer finished)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            ? text
            : null;
    }

    private static ProcessStartInfo WineStartInfo(TouchupCommand command)
    {
        var startInfo = Snow.Core.Platform.Wine.StartInfo(
            command.ExecutablePath, command.ArgumentList, Path.GetDirectoryName(command.ExecutablePath)!);
        var existing = Environment.GetEnvironmentVariable("WINEDLLOVERRIDES");
        startInfo.Environment["WINEDLLOVERRIDES"] = string.IsNullOrEmpty(existing) ? "mscoree=d" : existing + ";mscoree=d";
        return startInfo;
    }
}

public class TouchupStuckException(string message) : Exception(message)
{
    public virtual bool WorthAnotherTry => true;
}

public sealed class TouchupStillRunningException(int processId, string message) : TouchupStuckException(message)
{
    public int ProcessId { get; } = processId;
    public override bool WorthAnotherTry => false;
}

public sealed class TouchupDeclinedException() : TouchupStuckException(
    "Windows asked for permission to set the game up, but nobody chose Yes (the prompt closes by itself after 2 minutes). Try again and choose Yes.")
{
    public override bool WorthAnotherTry => false;
}

public sealed record TouchupCommand(string ExecutablePath, string Arguments)
{
    public IReadOnlyList<string> ArgumentList => Snow.Core.Platform.WindowsCommandLine.Split(Arguments);
}
