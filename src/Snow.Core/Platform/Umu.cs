using System.Formats.Tar;
using System.Security.Cryptography;
using Snow.Core.Net;

namespace Snow.Core.Platform;

public static class Umu
{
    public const string Version = "1.4.4";
    private const string Url = "https://github.com/Open-Wine-Components/umu-launcher/releases/download/1.4.4/umu-launcher-1.4.4-zipapp.tar";
    private const string Sha256 = "eb590691841f7fad3fc3ad8fd5db4ccb87849fe7948e62b28ece7a4ee48cc851";

    public const string GeProton = "GE-Proton";

    private static string OwnCopy => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "umu", Version, "umu-run");

    public static string? Executable =>
        FindOnPath("umu-run") ?? (File.Exists(OwnCopy) ? OwnCopy : null);

    public static bool IsNeeded => Wine.IsNeeded && Wine.Config.Runner == WineRunner.Umu && Executable is null;

    public static async Task InstallAsync(CancellationToken cancellationToken)
    {
        using var http = SnowHttp.Create();
        var archive = await http.GetByteArrayAsync(Url, cancellationToken).ConfigureAwait(false);
        var actual = Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant();
        if (actual != Sha256)
            throw new InvalidDataException($"umu-launcher download failed verification (sha256 {actual}).");

        using var tar = new TarReader(new MemoryStream(archive));
        while (await tar.GetNextEntryAsync(cancellationToken: cancellationToken).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType != TarEntryType.RegularFile || entry.Name.TrimStart('.', '/') != "umu/umu-run") continue;
            Directory.CreateDirectory(Path.GetDirectoryName(OwnCopy)!);
            var temp = OwnCopy + ".part";
            await entry.ExtractToFileAsync(temp, overwrite: true, cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.Move(temp, OwnCopy, overwrite: true);
            return;
        }
        throw new InvalidDataException("umu-launcher archive has no umu/umu-run.");
    }

    private static string? FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
}
