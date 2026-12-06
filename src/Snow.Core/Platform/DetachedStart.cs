using System.Diagnostics;

namespace Snow.Core.Platform;

public static class DetachedStart
{
    private const long MaxLog = 10L * 1024 * 1024;
    private static readonly string[] SetsidPaths = ["/usr/bin/setsid", "/bin/setsid"];

    private const string Script = "#!/bin/sh\nlog=\"$1\"; shift\nexec \"$@\" >>\"$log\" 2>&1 </dev/null\n";
    private const string WithoutLog = "exec \"$0\" \"$@\" >/dev/null 2>&1 </dev/null";

    private static int _logProblemReported;

    public static string LogFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "logs");

    public static DetachedStartInfo Detach(ProcessStartInfo start, string logName)
    {
        if (!OperatingSystem.IsLinux() || start.UseShellExecute || start.ArgumentList.Count > 0) return new(start, null);
        var setsid = SetsidPaths.FirstOrDefault(File.Exists);
        if (setsid is null) return new(start, null);
        try
        {
            Directory.CreateDirectory(LogFolder);
            var script = Path.Combine(LogFolder, "detach.sh");
            if (!File.Exists(script) || File.ReadAllText(script) != Script)
            {
                File.WriteAllText(script, Script);
                File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            var log = Path.Combine(LogFolder, string.Concat(logName.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_')) + ".log");
            if (File.Exists(log) && new FileInfo(log).Length > MaxLog) File.Delete(log);
            File.AppendAllText(log, $"\n--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} {start.FileName} ---\n");

            start.Arguments = $"-f {Quote(script)} {Quote(log)} {Quote(start.FileName)} {start.Arguments}".TrimEnd();
            start.FileName = setsid;
            return new(start, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            start.Arguments = $"-f /bin/sh -c {Quote(WithoutLog)} {Quote(start.FileName)} {start.Arguments}".TrimEnd();
            start.FileName = setsid;
            var problem = $"Could not write the game log in {LogFolder} ({ex.Message}); the game runs without a log.";
            return new(start, Interlocked.Exchange(ref _logProblemReported, 1) == 0 ? problem : null);
        }
    }

    private static string Quote(string arg) => "\"" + arg.Replace("\"", "\\\"") + "\"";
}

public sealed record DetachedStartInfo(ProcessStartInfo Start, string? LogProblem);
