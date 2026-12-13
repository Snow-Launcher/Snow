using System.Xml.Linq;

namespace Snow.Core.Game;

public enum Work { Install, Update }

public static class InstalledBuild
{
    private const string FileName = "snow-build.txt";

    public const string RecordPath = "__Installer/" + FileName;

    public sealed record Info(string? BuildId, string? Version, Work? Unfinished = null, string? Pinned = null);

    public static Info Read(string installDir)
    {
        string? buildId = null, version = null;
        foreach (var line in Lines(installDir) ?? [])
        {
            if (line.StartsWith("build=", StringComparison.Ordinal)) buildId = line["build=".Length..].Trim();
            else if (line.StartsWith("version=", StringComparison.Ordinal)) version = line["version=".Length..].Trim();
        }
        var unfinished = Unfinished(installDir);
        if (unfinished is null && ChangedElsewhere(installDir)) return new Info(null, InstallerVersion(installDir), null, Pinned(installDir));
        return new Info(string.IsNullOrEmpty(buildId) ? null : buildId, NullIfEmpty(version) ?? InstallerVersion(installDir), unfinished, Pinned(installDir));
    }

    private const string ManifestKey = "manifest=";

    private static string? RecordedManifest(string installDir) =>
        NullIfEmpty((Lines(installDir) ?? []).LastOrDefault(l => l.StartsWith(ManifestKey, StringComparison.Ordinal))?[ManifestKey.Length..]);

    private static string[] ManifestLine(string installDir) =>
        InstallerManifest.Load(installDir)?.GameVersion is { } version ? [ManifestKey + version] : [];

    private static bool ChangedElsewhere(string installDir) =>
        RecordedManifest(installDir) is { } recorded && InstallerManifest.Load(installDir)?.GameVersion is { } now && !SameVersion(recorded, now);

    public static bool CatchUp(string installDir, string buildId, string? version)
    {
        var recorded = Read(installDir);
        if (recorded is not { BuildId: not null, Unfinished: null } || RecordedManifest(installDir) is not null) return false;
        if (version is null || !SameVersion(InstallerManifest.Load(installDir)?.GameVersion, version)) return false;
        if (recorded.BuildId != buildId && (recorded.Version is null || SameVersion(recorded.Version, version))) return false;
        Record(installDir, buildId, version);
        return true;
    }

    private static bool SameVersion(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    public static void Record(string installDir, string buildId, string? version) =>
        Write(installDir, new[] { "build=" + buildId, "version=" + (version ?? "") }.Concat(ManifestLine(installDir)).Concat(PinLine(Pinned(installDir))));

    private const string PinKey = "pinned=";

    public static string? Pinned(string installDir) =>
        NullIfEmpty((Lines(installDir) ?? []).LastOrDefault(l => l.StartsWith(PinKey, StringComparison.Ordinal))?[PinKey.Length..]);

    public static void Pin(string installDir, string? buildId)
    {
        if (Pinned(installDir) == buildId) return;
        Write(installDir, (Lines(installDir) ?? []).Where(l => !l.StartsWith(PinKey, StringComparison.Ordinal)).Concat(PinLine(buildId)));
    }

    private static string[] PinLine(string? buildId) => buildId is null ? [] : [PinKey + buildId];

    private const string WorkKey = "unfinished=";

    public static bool HasRecord(string installDir) => Lines(installDir) is not null;

    public static bool IsComplete(string installDir) => HasRecord(installDir) && Unfinished(installDir) is null;

    public static Work? Unfinished(string installDir) =>
        (Lines(installDir) ?? []).Where(l => l.StartsWith(WorkKey, StringComparison.Ordinal))
            .Select(l => Enum.TryParse<Work>(l[WorkKey.Length..].Trim(), ignoreCase: true, out var work) ? work : Work.Update)
            .Cast<Work?>().LastOrDefault();

    public static void Begin(string installDir, Work work) =>
        Write(installDir, Kept(installDir).Append(WorkKey + work.ToString().ToLowerInvariant()));

    public static void Finish(string installDir)
    {
        if (Lines(installDir) is not null) Write(installDir, Kept(installDir));
    }

    private static List<string> Kept(string installDir) =>
        (Lines(installDir) ?? []).Where(l => !l.StartsWith(WorkKey, StringComparison.Ordinal)).ToList();

    private static string[]? Lines(string installDir)
    {
        var file = Path.Combine(installDir, "__Installer", FileName);
        try { return File.Exists(file) ? File.ReadAllLines(file) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void Write(string installDir, IEnumerable<string> lines)
    {
        var file = Path.Combine(installDir, "__Installer", FileName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Snow.Core.IO.AtomicFile.WriteAllLines(file, lines);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private const string DlcFileName = "snow-dlc-builds.txt";

    public const string InBaseGame = "in-base-game";

    public static string IncompleteFileName(string offerId) =>
        ".snow-incomplete-" + string.Concat(offerId.Select(c => char.IsLetterOrDigit(c) ? c : '-'));

    private static string IncompleteFile(string dlcDir, string offerId) => Path.Combine(dlcDir, IncompleteFileName(offerId));

    public static void MarkDlcIncomplete(string dlcDir, string offerId, bool incomplete)
    {
        var file = IncompleteFile(dlcDir, offerId);
        try
        {
            if (incomplete) { Directory.CreateDirectory(dlcDir); File.WriteAllText(file, ""); }
            else File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static bool IsDlcComplete(string dlcDir, string offerId) => !File.Exists(IncompleteFile(dlcDir, offerId));

    public static string? ReadDlc(string gameDir, string offerId) => DlcRecords(gameDir).GetValueOrDefault(offerId);

    public static void RecordDlc(string gameDir, string offerId, string buildId)
    {
        var records = DlcRecords(gameDir);
        records[offerId] = buildId;
        WriteDlcRecords(gameDir, records);
    }

    public static void ForgetDlc(string gameDir, string offerId)
    {
        var records = DlcRecords(gameDir);
        if (!records.Remove(offerId)) return;
        WriteDlcRecords(gameDir, records);
    }

    private static void WriteDlcRecords(string gameDir, Dictionary<string, string> records)
    {
        var file = Path.Combine(gameDir, "__Installer", DlcFileName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Snow.Core.IO.AtomicFile.WriteAllLines(file, records.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} {r.Value}"));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static Dictionary<string, string> DlcRecords(string gameDir)
    {
        var records = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(gameDir, "__Installer", DlcFileName);
        try
        {
            if (File.Exists(file))
                foreach (var line in File.ReadAllLines(file))
                    if (line.Split(' ', 2) is [var offer, var build] && offer.Length > 0 && build.Length > 0) records[offer] = build.Trim();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return records;
    }

    public static string? InstallerVersion(string installDir)
    {
        var file = Path.Combine(installDir, "__Installer", "installerdata.xml");
        try
        {
            return File.Exists(file) ? InstallerVersion(XDocument.Load(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { return null; }
    }

    internal static string? InstallerVersion(XDocument installerData) => InstallerManifest.Parse(installerData).VersionForUpdateCheck;

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
