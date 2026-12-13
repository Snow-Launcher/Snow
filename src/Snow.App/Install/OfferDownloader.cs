using Snow.Activation;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record DownloadSettings(int Jobs = 16, bool Resume = true, bool Verify = false, string? Only = null, int? Max = null,
    IReadOnlyList<string>? Languages = null, bool AllLanguages = false, DownloadLedger? Ledger = null, bool WithDlcs = false, string? Build = null)
{
    public bool Partial => Only is not null || Max is not null;

    public string? PinnedBuild => Build == BuildChoice.Live ? null : Build;
}

public sealed class OfferDownloader(SnowSession session, DownloadThrottle throttle)
{
    public async Task<IReadOnlyList<string>?> DownloadOfferAsync(string offerId, string label, string outDir, DownloadSettings settings,
        IReporter reporter, IProgress<DownloadStats>? progress = null, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await DownloadAsync(new ContentService(sal), offerId, label, outDir, settings, reporter, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<string>?> DownloadAsync(ContentService content, string offerId, string label, string outDir,
        DownloadSettings settings, IReporter reporter, IProgress<DownloadStats>? progress, CancellationToken cancellationToken,
        Action<GameBuild>? done = null)
    {
        var chosen = await content.GetBuildAsync(offerId, settings.Build, cancellationToken).ConfigureAwait(false);
        if (chosen is null) { reporter.Warn(settings.Build is null ? $"{label}: no builds available." : $"{label}: EA no longer offers that build."); return null; }
        var location = await content.GetDownloadUrlAsync(offerId, chosen.BuildId, cancellationToken).ConfigureAwait(false);
        if (location is null) { reporter.Warn($"{label}: no download URL returned."); return null; }

        var fullOut = Path.GetFullPath(outDir);
        reporter.Info($"{label}: reading archive index ...");
        var zip = new RemoteZipArchive(location.Url);
        var all = (await zip.ReadEntriesAsync(cancellationToken).ConfigureAwait(false)).Where(e => !e.IsDirectory).ToList();
        var selected = settings.Only is null ? all : all.Where(e => e.Name.StartsWith(settings.Only, StringComparison.OrdinalIgnoreCase)).ToList();
        if (settings.Max is int n) selected = selected.Take(n).ToList();
        settings.Ledger?.Record(fullOut, all.Select(e => e.Name));

        List<string>? languages = null;
        if (settings.Languages is { Count: > 0 } wanted && !settings.Partial &&
            all.FirstOrDefault(e => e.Name.Equals(LocaleFilter.InstallerDataPath, StringComparison.OrdinalIgnoreCase)) is { } installerData)
        {
            var first = await new GameDownloader(location.Url, throttle: throttle) { Concurrency = 1, Resume = settings.Resume }
                .DownloadAsync(new[] { installerData }, outDir, null, cancellationToken).ConfigureAwait(false);
            if (first.Success && LocaleFilter.Load(Path.Combine(fullOut, LocaleFilter.InstallerDataPath)) is { CanFilter: true } filter)
            {
                languages = wanted.Select(w => GameLanguage.Choose(w, filter.Locales.ToList())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var kept = selected.Where(e => filter.Keep(e.Name, languages)).ToList();
                reporter.Info($"Languages: {string.Join(", ", languages)} - leaving out {filter.Locales.Count - languages.Count} others " +
                              $"({DiskSpace.Human(selected.Except(kept).Sum(e => e.UncompressedSize))}). All of them: --all-languages");
                selected = kept;
            }
        }

        var verifyExisting = settings.Verify;
        if (!settings.Partial && !verifyExisting && Directory.Exists(fullOut) &&
            all.Any(e => e.Name.Equals(LocaleFilter.InstallerDataPath, StringComparison.OrdinalIgnoreCase)) &&
            !InstalledBuild.IsComplete(fullOut) &&
            selected.Count(e => File.Exists(Path.Combine(fullOut, e.Name))) is var present && present > 1)
        {
            verifyExisting = true;
            reporter.Info($"Found {present} of the game's files already in {fullOut}: using them (each checked by CRC), downloading the rest.");
        }

        var needed = selected.Sum(e => new FileInfo(Path.Combine(fullOut, e.Name)) is { Exists: true } f && f.Length == e.UncompressedSize ? 0 : e.UncompressedSize);
        if (DiskSpace.FreeSpace(fullOut) is long free && needed + Math.Max(needed / 50, 512L << 20) > free)
        {
            reporter.Warn($"{label}: not enough space - it needs {DiskSpace.Human(needed)}, {DiskSpace.Human(free)} is free on the drive of {fullOut}.");
            return null;
        }

        reporter.Info($"Downloading {selected.Count} of {all.Count} files ({DiskSpace.Human(selected.Sum(e => e.UncompressedSize))}) to {fullOut}");

        var downloader = new GameDownloader(location.Url, throttle: throttle) { Concurrency = settings.Jobs, Resume = settings.Resume, VerifyExisting = verifyExisting };
        var result = await downloader.DownloadAsync(selected, outDir, progress, cancellationToken).ConfigureAwait(false);

        if (result.Success)
        {
            if (!settings.Partial && File.Exists(Path.Combine(fullOut, LocaleFilter.InstallerDataPath)) &&
                all.Any(e => e.Name.Equals(LocaleFilter.InstallerDataPath, StringComparison.OrdinalIgnoreCase)))
            {
                if (!GameLanguage.RecordInstalled(fullOut, languages))
                    reporter.Warn($"{label}: installed, but Snow could not save which languages it has in {Path.Combine(fullOut, "__Installer")}.");
                InstalledBuild.Record(fullOut, chosen.BuildId, chosen.GameVersion);
            }
            done?.Invoke(chosen);
            reporter.Info($"Done. {result.Downloaded} downloaded, {result.Skipped} already present, " +
                          $"{DiskSpace.Human(result.BytesWritten)} total, all CRCs verified.");
            return selected.Select(e => e.Name).ToList();
        }
        reporter.Info($"Done with {result.Failures.Count} failure(s). {result.Downloaded} downloaded, {result.Skipped} skipped.");
        foreach (var (file, err) in result.Failures.Take(10)) reporter.Warn($"  FAILED {file}: {err}");
        if (result.Failures.Count > 10) reporter.Warn($"  ... and {result.Failures.Count - 10} more");
        return null;
    }

    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}
