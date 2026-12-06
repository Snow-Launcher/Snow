using System.Diagnostics;
using System.IO.Compression;
using Snow.Core.Net;
using Snow.Core.Platform;

namespace Snow.Content.Install;

public sealed class PunkBuster(IWineEnvironment wine)
{
    private const string PbSetupZipUrl = "http://www.evenbalance.com/downloads/W/gui/pbsetup.zip";
    public const string EulaUrl = "https://www.evenbalance.com/license.php";

    private const string AcceptEula = "--i-accept-the-pb-eula";

    public static readonly TimeSpan ServicesWithin = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan UpdateWithin = TimeSpan.FromMinutes(10);

    public static string? Abbreviation(string alias) => alias switch
    {
        "bf3" => "bf3",
        "bf4" => "bf4",
        "bfh" => "bfh",
        _ => null,
    };

    public static string ToolDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "Snow", "punkbuster");

    public static string? BundledServiceInstaller(string installDir)
    {
        string? dir = installDir;
        foreach (var part in new[] { "__Installer", "punkbuster", "redist" })
        {
            dir = dir is null || !Directory.Exists(dir) ? null
                : Directory.EnumerateDirectories(dir).FirstOrDefault(d => Path.GetFileName(d).Equals(part, StringComparison.OrdinalIgnoreCase));
        }
        return dir is null ? null
            : Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileName(f).Equals("pbsvc.exe", StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] SystemDirs = { "syswow64", "system32" };

    public bool ServicesInstalled
    {
        get
        {
            var windows = wine.IsNeeded
                ? Path.Combine(wine.DriveC, "windows")
                : Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return SystemDirs.Any(sys =>
                File.Exists(Path.Combine(windows, sys, "PnkBstrA.exe")) || File.Exists(Path.Combine(windows, sys.ToUpperInvariant(), "PnkBstrA.exe")));
        }
    }

    public static bool ClientInstalled(string installDir) =>
        File.Exists(Path.Combine(installDir, "pb", "pbcl.dll")) || File.Exists(Path.Combine(installDir, "pb", "pbcl.d64"));

    public async Task<int?> InstallServicesAsync(string pbsvcPath, CancellationToken cancellationToken) =>
        await RunAsync(pbsvcPath, $"/i --no-prompts --no-display {AcceptEula}", Path.GetDirectoryName(pbsvcPath)!, ServicesWithin, cancellationToken)
            .ConfigureAwait(false);

    public static async Task<string> EnsurePbSetupAsync(CancellationToken cancellationToken)
    {
        var exe = Path.Combine(ToolDir, "pbsetup.exe");
        if (File.Exists(exe)) return exe;

        Directory.CreateDirectory(ToolDir);
        var zip = Path.Combine(ToolDir, "pbsetup.zip.part");
        try
        {
            using (var http = SnowHttp.Create())
            using (var response = await http.GetAsync(PbSetupZipUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(zip);
                await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
            ExtractPbSetup(zip, exe);
        }
        finally { File.Delete(zip); }
        return exe;
    }

    internal static void ExtractPbSetup(string zip, string exe)
    {
        var part = exe + ".part";
        try
        {
            using (var archive = ZipFile.OpenRead(zip))
            {
                var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("pbsetup.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("EvenBalance's pbsetup.zip has no pbsetup.exe.");
                entry.ExtractToFile(part, overwrite: true);
            }
            File.Move(part, exe, overwrite: true);
        }
        finally { File.Delete(part); }
    }

    public async Task<int?> UpdateAsync(IEnumerable<(string Abbreviation, string InstallDir)> games, CancellationToken cancellationToken)
    {
        var exe = await EnsurePbSetupAsync(cancellationToken).ConfigureAwait(false);
        foreach (var (abbreviation, installDir) in games)
            AddGame(abbreviation, wine.IsNeeded ? wine.ToWindowsPath(installDir) : Path.GetFullPath(installDir));
        return await RunAsync(exe, $"{AcceptEula} -q -u", ToolDir, UpdateWithin, cancellationToken).ConfigureAwait(false);
    }

    private static string UserList => Path.Combine(ToolDir, "pbuser.htm");

    private static void AddGame(string abbreviation, string gamePath)
    {
        var line = $"<p> game {abbreviation} {gamePath.TrimEnd('\\', '/')}\\";
        var prefix = $"<p> game {abbreviation} ";
        var lines = File.Exists(UserList)
            ? File.ReadAllLines(UserList).Where(l => l.Length > 0 && !l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<string>();
        lines.Add(line);
        File.WriteAllText(UserList, string.Concat(lines.Select(l => l + "\r\n")));
    }

    private async Task<int?> RunAsync(string exe, string arguments, string workingDirectory, TimeSpan within, CancellationToken cancellationToken)
    {
        var startInfo = wine.IsNeeded
            ? wine.StartInfo(exe, arguments, workingDirectory)
            : new ProcessStartInfo(exe, arguments) { WorkingDirectory = workingDirectory, UseShellExecute = true, Verb = "runas" };
        using var process = (wine.IsNeeded ? Snow.Core.Platform.Wine.StartQuietly(startInfo) : Process.Start(startInfo))
            ?? throw new InvalidOperationException($"Couldn't start {Path.GetFileName(exe)}.");
        return await WaitOrStopAsync(process, within, () => StopInPrefix(Path.GetFileName(exe)), cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<int?> WaitOrStopAsync(Process process, TimeSpan within, Action stopLeftovers, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(within);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException) { }
            stopLeftovers();
            return null;
        }
    }

    private void StopInPrefix(string fileName)
    {
        if (wine.IsNeeded) PrefixProcesses.Stop(PrefixProcesses.Named(wine.Prefix, fileName));
    }
}
