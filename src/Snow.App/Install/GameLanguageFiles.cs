using Snow.Activation;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class GameLanguageFiles(SnowSession session, IWineEnvironment wine, DownloadThrottle throttle, GameFolderAccess access)
{
    public async Task<bool> AddLanguageAsync(GameProfile profile, string dir, string locale, DownloadSettings settings, IReporter reporter,
        IProgress<DownloadStats>? progress = null, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(profile.Id);
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(dir)) { reporter.Warn($"{profile.DisplayName} is running; close it first."); return false; }
        if (!await access.EnsureAsync(profile.DisplayName, dir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (LocaleFilter.Load(Path.Combine(dir, LocaleFilter.InstallerDataPath)) is not { CanFilter: true } filter)
        {
            reporter.Warn($"{profile.DisplayName} doesn't say which files are {locale}'s; download it with --all-languages.");
            return false;
        }
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        var build = await content.GetBuildAsync(profile.OfferId!, InstalledBuild.Pinned(dir), cancellationToken).ConfigureAwait(false);
        var location = build is null ? null : await content.GetDownloadUrlAsync(profile.OfferId!, build.BuildId, cancellationToken).ConfigureAwait(false);
        if (location is null) { reporter.Warn($"{profile.DisplayName}: no download available."); return false; }

        var entries = (await new RemoteZipArchive(location.Url).ReadEntriesAsync(cancellationToken).ConfigureAwait(false))
            .Where(e => !e.IsDirectory && filter.IsLanguageFile(e.Name) && filter.Keep(e.Name, new[] { locale })).ToList();
        settings.Ledger?.Record(dir, entries.Select(e => e.Name));
        reporter.Info($"Downloading {profile.DisplayName}'s {locale} files ({entries.Count}, {DiskSpace.Human(entries.Sum(e => e.UncompressedSize))}) ...");
        var result = await new GameDownloader(location.Url, throttle: throttle) { Concurrency = settings.Jobs, Resume = true }
            .DownloadAsync(entries, dir, progress, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            foreach (var (file, err) in result.Failures.Take(5)) reporter.Warn($"  FAILED {file}: {err}");
            return false;
        }
        GameLanguage.RecordInstalled(dir, GameLanguage.Installed(dir).Append(locale));
        reporter.Info($"{locale} is on disk.");
        return true;
    }

    public static IReadOnlyList<FileInfo> LanguageFilesToPrune(string dir, IReadOnlyCollection<string> keep)
    {
        if (LocaleFilter.Load(Path.Combine(dir, LocaleFilter.InstallerDataPath)) is not { CanFilter: true } filter) return Array.Empty<FileInfo>();
        return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(dir, f.FullName).Replace('\\', '/') is var rel && filter.IsLanguageFile(rel) && !filter.Keep(rel, keep))
            .ToList();
    }

    public static long PruneLanguages(string dir, IReadOnlyCollection<string> keep)
    {
        long freed = 0;
        foreach (var file in LanguageFilesToPrune(dir, keep))
        {
            freed += file.Length;
            file.Delete();
        }
        GameLanguage.RecordInstalled(dir, keep);
        return freed;
    }

    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}
