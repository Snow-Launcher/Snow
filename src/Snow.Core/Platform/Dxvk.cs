using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Snow.Core.Net;

namespace Snow.Core.Platform;

public sealed class Dxvk(IWineEnvironment wine, IMachineRegistry registry)
{
    public const string Version = "3.1.1";
    private const string Url = "https://github.com/doitsujin/dxvk/releases/download/v3.1.1/dxvk-3.1.1.tar.gz";
    private const string Sha256 = "40565b4a724aadc4433fa4e010b4b23916d9b1f1baeee64e17186db94f54e608";
    private static readonly string[] Dlls = { "d3d8", "d3d9", "d3d10core", "d3d11", "dxgi" };

    private string MarkerFile => Path.Combine(wine.Prefix, ".snow-dxvk");

    public string? InstalledVersion()
    {
        try { return File.Exists(MarkerFile) ? File.ReadAllText(MarkerFile).Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool IsNeeded => wine.IsNeeded && wine.Runner == WineRunner.Wine
        && (InstalledVersion() != Version || !DllsInPlace());

    private bool DllsInPlace()
    {
        foreach (var dir in TargetDirs().Values)
        foreach (var dll in Dlls)
        {
            try
            {
                using var file = File.OpenRead(Path.Combine(dir, dll + ".dll"));
                var header = new byte[0x80];
                var read = file.Read(header, 0, header.Length);
                if (System.Text.Encoding.ASCII.GetString(header, 0, read).Contains("Wine builtin DLL")) return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        return true;
    }

    private Dictionary<string, string> TargetDirs()
    {
        var windows = Path.Combine(wine.DriveC, "windows");
        return wine.Is64BitPrefix
            ? new Dictionary<string, string> { ["x64"] = Path.Combine(windows, "system32"), ["x32"] = Path.Combine(windows, "syswow64") }
            : new Dictionary<string, string> { ["x32"] = Path.Combine(windows, "system32") };
    }

    public async Task InstallAsync(CancellationToken cancellationToken)
    {
        using var http = SnowHttp.Create();
        var archive = await http.GetByteArrayAsync(Url, cancellationToken).ConfigureAwait(false);
        var actual = Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant();
        if (actual != Sha256)
            throw new InvalidDataException($"DXVK download failed verification (sha256 {actual}).");

        var targets = TargetDirs();

        using var gzip = new GZipStream(new MemoryStream(archive), CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync(cancellationToken: cancellationToken).ConfigureAwait(false) is { } entry)
        {
            var parts = entry.Name.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (entry.EntryType != TarEntryType.RegularFile || parts.Length != 3) continue;
            if (!targets.TryGetValue(parts[1], out var dir)) continue;
            if (!Dlls.Contains(Path.GetFileNameWithoutExtension(parts[2])) || !parts[2].EndsWith(".dll", StringComparison.Ordinal)) continue;
            await entry.ExtractToFileAsync(Path.Combine(dir, parts[2]), overwrite: true, cancellationToken).ConfigureAwait(false);
        }

        foreach (var dll in Dlls)
        {
            if (!registry.SetUserValue(@"Software\Wine\DllOverrides", dll, "native,builtin"))
                throw new InvalidOperationException($"Could not set the Wine DLL override for {dll}.");
        }
        await File.WriteAllTextAsync(MarkerFile, Version, cancellationToken).ConfigureAwait(false);
    }
}
