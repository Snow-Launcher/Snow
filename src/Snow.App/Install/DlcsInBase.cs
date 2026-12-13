using Snow.Content.Download;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public static class DlcsInBase
{
    public static async Task ApplyAsync(SalGraphQlClient sal, GameProfile profile, string gameDir, IReporter reporter, CancellationToken cancellationToken)
    {
        try
        {
            var dlcs = await LibraryService.FindDlcsAsync(sal, profile, gameDir, cancellationToken).ConfigureAwait(false);
            if (dlcs.Count == 0) return;
            var content = new ContentService(sal);
            if (await EntriesAsync(content, profile.OfferId!, InstalledBuild.Pinned(gameDir), cancellationToken).ConfigureAwait(false) is not { } game) return;
            foreach (var dlc in dlcs)
            {
                if (await EntriesAsync(content, dlc.Dlc.OfferId, null, cancellationToken).ConfigureAwait(false) is not { } files) continue;
                var recorded = InstalledBuild.ReadDlc(gameDir, dlc.Dlc.OfferId) == InstalledBuild.InBaseGame;
                if (!Covered(files, game))
                {
                    if (recorded) InstalledBuild.ForgetDlc(gameDir, dlc.Dlc.OfferId);
                    continue;
                }
                if (recorded) continue;
                var removed = OwnFolder(gameDir, dlc.Dir) && Directory.Exists(dlc.Dir) && RemoveFolder(dlc.Dir, dlc.Dlc.Name, reporter);
                InstalledBuild.RecordDlc(gameDir, dlc.Dlc.OfferId, InstalledBuild.InBaseGame);
                reporter.Info(removed
                    ? $"{dlc.Dlc.Name} is part of {profile.DisplayName} now; its separate folder is removed."
                    : $"{dlc.Dlc.Name} is part of {profile.DisplayName} now.");
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Fallback.Report(reporter, "Checking which DLCs the game now contains", ex);
        }
    }

    public static bool Covered(IEnumerable<ZipEntry> dlc, IEnumerable<ZipEntry> game)
    {
        var inGame = game.Where(e => !e.IsDirectory).Select(e => Key(e.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var payload = dlc.Where(e => !e.IsDirectory).Select(e => Key(e.Name))
            .Where(n => !n.StartsWith("__Installer/", StringComparison.OrdinalIgnoreCase) && !n.Equals("package.mft", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return payload.Count > 0 && payload.All(inGame.Contains);
    }

    public static void RemoveOldBf3Packs(GameProfile profile, string gameDir, IEnumerable<string> build, IReporter reporter)
    {
        if (profile.Id != KnownGames.Bf3.Alias) return;
        foreach (var pack in BaseGameMaps.PacksIn(build).Order())
        {
            var folder = HostPath.Combine(gameDir, $"Update/Xpack{pack.ToString(CultureInfo.InvariantCulture)}");
            if (Directory.Exists(folder) && OwnFolder(gameDir, folder) && RemoveFolder(folder, $"Update/Xpack{pack}", reporter))
                reporter.Info($"{profile.DisplayName}: removed the old Update/Xpack{pack} folder; the game itself comes with these maps now.");
        }
        var update = HostPath.Combine(gameDir, "Update");
        try { if (Directory.Exists(update) && !Directory.EnumerateFileSystemEntries(update).Any()) Directory.Delete(update); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool RemoveFolder(string folder, string? name, IReporter reporter)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reporter.Warn($"{name}: couldn't remove its old folder ({ex.Message}).");
            return false;
        }
    }

    internal static bool OwnFolder(string gameDir, string dlcDir)
    {
        var game = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var dir = Path.GetFullPath(dlcDir).TrimEnd(Path.DirectorySeparatorChar);
        return dir.StartsWith(game, StringComparison.Ordinal) && dir.Length > game.Length;
    }

    private static async Task<List<ZipEntry>?> EntriesAsync(ContentService content, string offerId, string? buildId, CancellationToken cancellationToken)
    {
        if (await content.GetBuildAsync(offerId, buildId, cancellationToken).ConfigureAwait(false) is not { } build) return null;
        if (await content.GetDownloadUrlAsync(offerId, build.BuildId, cancellationToken).ConfigureAwait(false) is not { } location) return null;
        return (await new RemoteZipArchive(location.Url).ReadEntriesAsync(cancellationToken).ConfigureAwait(false)).Where(e => !e.IsDirectory).ToList();
    }

    private static string Key(string name) => ManifestPathPattern.Normalize(name);
}
