using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Snow.Core.Platform;

public static partial class WineVersion
{
    public static readonly Version Tested = new(11, 0);

    private static readonly ConcurrentDictionary<string, Version?> Known = new(StringComparer.Ordinal);

    [GeneratedRegex(@"wine-(\d+)\.(\d+)")]
    private static partial Regex VersionPattern();

    public static Version? Parse(string? output) =>
        VersionPattern().Match(output ?? "") is { Success: true } m
            ? new Version(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;

    public static string? OlderNote(Version? version) =>
        version is not null && version < Tested
            ? $"Wine {version} is older than {Tested}, the version Snow is tested with: games may not start. umu (recommended) brings its own tested Proton."
            : null;

    public static Version? Of(string wineBinary) => Known.GetOrAdd(wineBinary, Read);

    private static Version? Read(string wineBinary)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(wineBinary, "--version")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000)) return null;
            return process.ExitCode == 0 ? Parse(output) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }
}
