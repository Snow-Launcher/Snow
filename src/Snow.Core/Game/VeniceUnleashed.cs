using System.Diagnostics;
using System.IO.Compression;
using Snow.Core.Net;
using Snow.Core.Platform;

namespace Snow.Core.Game;

public static class VeniceUnleashed
{
    private const string ZipUrl = "https://veniceunleashed.net/files/vu.zip";
    public const string ProcessName = "vu";

    private const string ShaderCompiler = "d3dcompiler_47.dll";

    private static readonly string[] BesideTheExe = [ShaderCompiler, "msvcp140.dll"];

    private const string DllOverrides = "d3dcompiler_47=n,b";

    private const string PulseLatencyMs = "60";

    public static string ClientDir => Path.Combine(LocalAppData(), "VeniceUnleashed", "client");
    public static string Executable => Path.Combine(ClientDir, "vu.exe");
    public static bool IsRunning
    {
        get
        {
            var processes = GameProcesses.Find(ProcessName);
            try { return processes.Any(p => GameProcesses.CommandLine(p)?.Contains("-crashserver", StringComparison.OrdinalIgnoreCase) != true); }
            finally { foreach (var p in processes) p.Dispose(); }
        }
    }
    public static bool IsInstalled =>File.Exists(Executable) && File.Exists(Path.Combine(ClientDir, "vubin", "vu-core.dll"));

    public static async Task InstallAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(ClientDir);
        var zip = Path.Combine(ClientDir, "vu.zip.part");
        try
        {
            using (var http = SnowHttp.Create())
            using (var response = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(zip);
                await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
            ZipFile.ExtractToDirectory(zip, ClientDir, overwriteFiles: true);
        }
        finally { File.Delete(zip); }
        if (!IsInstalled) throw new InvalidDataException("The VU download has no vu.exe/vu-core.dll.");
        PrepareForWine();
    }

    public static ProcessStartInfo StartInfo(string bf3Dir, string extraArgs)
    {
        var gamePath = (Wine.IsNeeded ? Wine.ToWindowsPath(bf3Dir) : Path.GetFullPath(bf3Dir)).TrimEnd('\\') + "\\\\";
        var commandLine = $"-gamepath \"{gamePath}\" {extraArgs}".TrimEnd();
        if (!Wine.IsNeeded)
            return new ProcessStartInfo(Executable, commandLine) { WorkingDirectory = ClientDir, UseShellExecute = false };

        PrepareForWine();
        var start = Wine.StartInfo(Executable, commandLine, ClientDir);
        var overrides = Environment.GetEnvironmentVariable("WINEDLLOVERRIDES");
        start.Environment["WINEDLLOVERRIDES"] = string.IsNullOrEmpty(overrides) ? DllOverrides : $"{DllOverrides};{overrides}";
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PULSE_LATENCY_MSEC")))
            start.Environment["PULSE_LATENCY_MSEC"] = PulseLatencyMs;
        return start;
    }

    public static ProcessStartInfo HandoverInfo(string request)
    {
        var commandLine = $"\"{request}\"";
        return Wine.IsNeeded
            ? Wine.StartInfo(Executable, commandLine, ClientDir)
            : new ProcessStartInfo(Executable, commandLine) { WorkingDirectory = ClientDir, UseShellExecute = false };
    }

    private static void PrepareForWine()
    {
        if (!Wine.IsNeeded) return;
        foreach (var dll in BesideTheExe)
        {
            var bundled = Path.Combine(ClientDir, "vubin", dll);
            var beside = Path.Combine(ClientDir, dll);
            if (File.Exists(bundled) && (!File.Exists(beside) || new FileInfo(beside).Length != new FileInfo(bundled).Length))
                File.Copy(bundled, beside, overwrite: true);
        }
    }

    private static string LocalAppData()
    {
        if (!Wine.IsNeeded)
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return Wine.LocalAppData();
    }
}
