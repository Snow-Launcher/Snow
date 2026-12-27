using System.Text;
using System.Xml.Linq;

namespace Snow.Activation;

public sealed record OoaLicense(
    string? MachineHash, string? ContentId, string? UserId, string? StartTime, string? GrantTime, string RawXml,
    string? GameToken = null, string? Nonce = null, string? EndTime = null)
{
    private const uint FirstVersionWithoutNonceInGameLicenses = 4;

    public bool HasGameToken => !string.IsNullOrEmpty(GameToken);

    public bool IsExpired(DateTimeOffset now) => Time(EndTime) is { } end && end <= now;

    internal bool IsOlderThan(OoaLicense other) => Time(GrantTime) is { } mine && Time(other.GrantTime) is { } theirs && mine < theirs;

    private static DateTimeOffset? Time(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    public bool IsWrongSnowLicense(uint ooaVersion, Func<string> computedHash) =>
        ooaVersion >= FirstVersionWithoutNonceInGameLicenses && !HasGameToken && !string.IsNullOrEmpty(Nonce)
        && MachineHash is not null && MachineHash != computedHash();
}

public sealed record GameTokenBackup(bool IsSaved, string? Failure)
{
    public static readonly GameTokenBackup NotNeeded = new(false, null);
    public static readonly GameTokenBackup Saved = new(true, null);

    public static GameTokenBackup Failed(string reason) => new(false, reason);
}

public static class LicenseStore
{
    public static string LicenseDir => Path.Combine(
        Snow.Core.Platform.Wine.IsNeeded
            ? Path.Combine(Snow.Core.Platform.Wine.DriveC, "ProgramData")
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Electronic Arts", "EA Services", "License");

    public static string PathFor(string contentId) => Path.Combine(LicenseDir, contentId + ".dlf");

    public static bool Exists(string contentId) => File.Exists(PathFor(contentId));

    public static OoaLicense? Read(string contentId) => ReadFile(PathFor(contentId));

    private static OoaLicense? ReadFile(string path)
    {
        if (!File.Exists(path)) return null;

        var blob = File.ReadAllBytes(path);
        if (blob.Length <= OoaCrypto.SignatureRegion) return null;

        byte[] plain;
        try { plain = OoaCrypto.Decrypt(blob.AsSpan(OoaCrypto.SignatureRegion)); }
        catch { return null; }

        var xml = Encoding.UTF8.GetString(plain);
        return Parse(xml);
    }

    public static OoaLicense Parse(string xml)
    {
        string? Field(string local)
        {
            try
            {
                var doc = XDocument.Parse(xml);
                return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == local)?.Value;
            }
            catch (System.Xml.XmlException) { return null; }
        }

        return new OoaLicense(
            Field("MachineHash"), Field("ContentId"), Field("UserId"),
            Field("StartTime"), Field("GrantTime"), xml, Field("GameToken"), Field("Nonce"), Field("EndTime"));
    }

    public static void Write(string contentId, byte[] signature, byte[] encryptedBody)
    {
        Directory.CreateDirectory(LicenseDir);
        BackupOnce(contentId);

        var sig = signature.Length >= OoaCrypto.SignatureRegion
            ? signature[..OoaCrypto.SignatureRegion]
            : Pad(signature, OoaCrypto.SignatureRegion);

        var blob = new byte[OoaCrypto.SignatureRegion + encryptedBody.Length];
        sig.CopyTo(blob, 0);
        encryptedBody.CopyTo(blob, OoaCrypto.SignatureRegion);

        Snow.Core.IO.AtomicFile.WriteAllBytes(PathFor(contentId), blob);
        Snow.Core.IO.AtomicFile.WriteAllBytes(Path.Combine(LicenseDir, contentId + "_cached.dlf"), blob);
    }

    private static string RememberedPath(string contentId) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "licenses", contentId + ".dlf");

    public static GameTokenBackup RememberGameToken(string contentId)
    {
        if (Read(contentId) is not { HasGameToken: true }) return GameTokenBackup.NotNeeded;
        var target = RememberedPath(contentId);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(PathFor(contentId), target, overwrite: true);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return GameTokenBackup.Saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return GameTokenBackup.Failed(
                $"Could not keep the game's license for {contentId} in {Path.GetDirectoryName(target)} ({ex.Message}); " +
                "check that folder's permissions, or the game will ask for its activation login again.");
        }
    }

    public static bool RestoreRemembered(string contentId, string machineHash)
    {
        var remembered = RememberedPath(contentId);
        if (ReadFile(remembered) is not { HasGameToken: true } lic || lic.MachineHash != machineHash || lic.IsExpired(DateTimeOffset.UtcNow)) return false;
        Directory.CreateDirectory(LicenseDir);
        BackupOnce(contentId);
        File.Copy(remembered, PathFor(contentId), overwrite: true);
        File.Copy(remembered, Path.Combine(LicenseDir, contentId + "_cached.dlf"), overwrite: true);
        return true;
    }

    private static string StoreDir => Path.GetDirectoryName(RememberedPath("license"))!;

    public static string? KeepIssued(string contentId)
    {
        try { KeepIssued(contentId, LicenseDir, StoreDir); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not store the license for {contentId} in {StoreDir} ({ex.Message}); it may have to be requested again later.";
        }
    }

    internal static void KeepIssued(string contentId, string licenseDir, string storeDir)
    {
        var primary = Path.Combine(licenseDir, contentId + ".dlf");
        if (!File.Exists(primary)) return;
        foreach (var file in new[] { Path.Combine(licenseDir, contentId + "_cached.dlf"), primary })
        {
            if (ReadFile(file) is not { MachineHash: { } hash } license || StoredPath(storeDir, contentId, hash) is not { } target) continue;
            if (ReadFile(target) is { } stored && ((!license.HasGameToken && stored.HasGameToken) || (license.HasGameToken == stored.HasGameToken && license.IsOlderThan(stored)))) continue;
            var blob = File.ReadAllBytes(file);
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(blob)) continue;
            Directory.CreateDirectory(storeDir);
            Snow.Core.IO.AtomicFile.WriteAllBytes(target, blob);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    public static bool RestoreIssued(string contentId, string machineHash) => RestoreIssued(contentId, machineHash, LicenseDir, StoreDir);

    internal static bool RestoreIssued(string contentId, string machineHash, string licenseDir, string storeDir)
    {
        var primary = Path.Combine(licenseDir, contentId + ".dlf");
        if (!File.Exists(primary) || StoredPath(storeDir, contentId, machineHash) is not { } stored 
            || ReadFile(stored) is not { } license || license.MachineHash != machineHash || license.IsExpired(DateTimeOffset.UtcNow)) return false;
        var blob = File.ReadAllBytes(stored);
        Snow.Core.IO.AtomicFile.WriteAllBytes(primary, blob);
        Snow.Core.IO.AtomicFile.WriteAllBytes(Path.Combine(licenseDir, contentId + "_cached.dlf"), blob);
        return true;
    }

    private static string? StoredPath(string storeDir, string contentId, string machineHash) =>
        machineHash.Length > 0 && machineHash.All(char.IsAsciiHexDigit) ? Path.Combine(storeDir, $"{contentId}.{machineHash.ToLowerInvariant()}.dlf") : null;

    public static bool HasBackup(string contentId) => File.Exists(PathFor(contentId) + ".bak");

    public static bool Restore(string contentId)
    {
        var primary = PathFor(contentId);
        var cached = Path.Combine(LicenseDir, contentId + "_cached.dlf");
        var restored = false;
        if (File.Exists(primary + ".bak")) { File.Copy(primary + ".bak", primary, overwrite: true); restored = true; }
        if (File.Exists(cached + ".bak")) { File.Copy(cached + ".bak", cached, overwrite: true); }
        return restored;
    }

    private static void BackupOnce(string contentId)
    {
        var primary = PathFor(contentId);
        var cached = Path.Combine(LicenseDir, contentId + "_cached.dlf");
        if (File.Exists(primary) && !File.Exists(primary + ".bak")) File.Copy(primary, primary + ".bak");
        if (File.Exists(cached) && !File.Exists(cached + ".bak")) File.Copy(cached, cached + ".bak");
    }

    private static byte[] Pad(byte[] source, int length)
    {
        var result = new byte[length];
        Array.Copy(source, result, Math.Min(source.Length, length));
        return result;
    }
}
