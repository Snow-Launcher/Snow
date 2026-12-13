using Snow.Activation;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record UpdateChanges(IReadOnlyList<(string Name, long Download)> Files, int Total)
{
    public long DownloadBytes => Files.Sum(f => f.Download);
}

public sealed record UpdateCheck(GameProfile Profile, string Dir, string? Installed, string? Live, UpdateState State, string? Detail)
{
    public IReadOnlyList<DlcStatus> Dlcs { get; init; } = Array.Empty<DlcStatus>();

    public bool BaseUpToDate { get; init; }

    public bool Pinned { get; init; }

    public IReadOnlyList<string> DifferingFiles { get; init; } = Array.Empty<string>();
}

public enum UpdateState { UpToDate, Available, NoBuild }

public sealed class GameUpdates(SnowSession session, IWineEnvironment wine, DownloadThrottle throttle, OfferDownloader downloader, GameSetup setup, GameFolderAccess access)
{
    public static string PinnedText(GameProfile profile) =>
        $"{profile.DisplayName} stays at this build; updates leave it alone. The newest again: snow download {profile.Id} --build {BuildChoice.Live}";

    public Task<UpdateCheck> CheckUpdateAsync(GameProfile profile, string dir, CancellationToken cancellationToken = default) =>
        CheckUpdateAsync(profile, dir, InstalledBuild.Pinned(dir), cancellationToken);

    private async Task<UpdateCheck> CheckUpdateAsync(GameProfile profile, string dir, string? build, CancellationToken cancellationToken)
    {
        var pinned = build is not (null or BuildChoice.Live);
        if (pinned && InstalledBuild.Read(dir) is { Unfinished: null } at && at.BuildId == build)
            return new UpdateCheck(profile, dir, at.Version, at.Version, UpdateState.UpToDate, null) { Pinned = true };
        using var wineScope = wine.ForGame(profile.Id);
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        var check = await CheckBaseAsync(content, profile, dir, build, cancellationToken).ConfigureAwait(false);
        if (check.State == UpdateState.NoBuild) return check;
        if (pinned) return check with { Pinned = true };
        var dlcs = await OutdatedDlcsAsync(sal, content, profile, dir, cancellationToken).ConfigureAwait(false);
        if (dlcs.Count == 0) return check;
        var names = string.Join(", ", dlcs.Select(d => d.Dlc.Name));
        return check.State == UpdateState.Available
            ? check with { Detail = $"{check.Detail}; DLC: {names}", Dlcs = dlcs }
            : check with { State = UpdateState.Available, Detail = $"DLC: {names}", Dlcs = dlcs, BaseUpToDate = true };
    }

    private static async Task<UpdateCheck> CheckBaseAsync(ContentService content, GameProfile profile, string dir, string? build, CancellationToken cancellationToken)
    {
        var live = await content.GetBuildAsync(profile.OfferId!, build, cancellationToken).ConfigureAwait(false);
        var installed = InstalledBuild.Read(dir);
        if (live is null) return new UpdateCheck(profile, dir, installed.Version, null, UpdateState.NoBuild,
            build is null or BuildChoice.Live ? "EA serves no build" : $"EA no longer offers the build it stays at. The newest: snow download {profile.Id} --build {BuildChoice.Live}");
        if (installed.Unfinished is not null)
            return new UpdateCheck(profile, dir, installed.Version, live.GameVersion, UpdateState.Available, "the last update didn't finish");
        if (InstalledBuild.CatchUp(dir, live.BuildId, live.GameVersion))
            return new UpdateCheck(profile, dir, live.GameVersion, live.GameVersion, UpdateState.UpToDate, null);
        if (installed.BuildId is { } id)
            return new UpdateCheck(profile, dir, installed.Version, live.GameVersion,
                id == live.BuildId ? UpdateState.UpToDate : UpdateState.Available, id == live.BuildId ? null : "a newer build");
        if (installed.Version is { } version && live.GameVersion is { } liveVersion)
        {
            var same = string.Equals(version, liveVersion, StringComparison.OrdinalIgnoreCase);
            if (same) InstalledBuild.Record(dir, live.BuildId, live.GameVersion);
            return new UpdateCheck(profile, dir, version, liveVersion, same ? UpdateState.UpToDate : UpdateState.Available, same ? null : "a newer version");
        }

        if (InstallerManifest.Load(dir)?.GameVersion is { } manifestVersion && live.GameVersion is { } liveGameVersion &&
            string.Equals(manifestVersion, liveGameVersion, StringComparison.OrdinalIgnoreCase))
        {
            InstalledBuild.Record(dir, live.BuildId, live.GameVersion);
            return new UpdateCheck(profile, dir, manifestVersion, liveGameVersion, UpdateState.UpToDate, null);
        }

        var location = await content.GetDownloadUrlAsync(profile.OfferId!, live.BuildId, cancellationToken).ConfigureAwait(false);
        if (location is null) return new UpdateCheck(profile, dir, installed.Version, live.GameVersion, UpdateState.NoBuild, "no download URL");
        var entries = await NeededEntriesAsync(location.Url, dir, profile, cancellationToken).ConfigureAwait(false);
        var differingFiles = entries.Where(e => !SameSize(dir, e)).Select(e => e.Name).ToList();
        var differing = differingFiles.Count;
        if (differing == 0) InstalledBuild.Record(dir, live.BuildId, live.GameVersion);
        return new UpdateCheck(profile, dir, installed.Version, live.GameVersion,
            differing == 0 ? UpdateState.UpToDate : UpdateState.Available, differing == 0 ? null : $"{differing} files differ") { DifferingFiles = differingFiles };
    }

    private static async Task<IReadOnlyList<DlcStatus>> OutdatedDlcsAsync(SalGraphQlClient sal, ContentService content, GameProfile profile, string dir,
        CancellationToken cancellationToken)
    {
        var outdated = new List<DlcStatus>();
        foreach (var dlc in (await LibraryService.FindDlcsAsync(sal, profile, dir, cancellationToken).ConfigureAwait(false)).Where(d => d.Installed && !d.InBase))
        {
            var live = await content.GetLiveBuildAsync(dlc.Dlc.OfferId, cancellationToken).ConfigureAwait(false);
            if (live is null) continue;
            if (InstalledBuild.ReadDlc(dir, dlc.Dlc.OfferId) is { } recorded)
            {
                if (recorded != live.BuildId) outdated.Add(dlc);
                continue;
            }
            var location = await content.GetDownloadUrlAsync(dlc.Dlc.OfferId, live.BuildId, cancellationToken).ConfigureAwait(false);
            if (location is null) continue;
            var entries = (await new RemoteZipArchive(location.Url).ReadEntriesAsync(cancellationToken).ConfigureAwait(false)).Where(e => !e.IsDirectory);
            if (entries.All(e => SameSize(dlc.Dir, e))) InstalledBuild.RecordDlc(dir, dlc.Dlc.OfferId, live.BuildId);
            else outdated.Add(dlc);
        }
        return outdated;
    }

    public async Task<bool> UpdateGameAsync(GameProfile profile, string dir, DownloadSettings settings, IReporter reporter,
        IProgress<DownloadStats>? progress = null, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(profile.Id);
        settings = settings with { Build = settings.Build ?? InstalledBuild.Pinned(dir) };
        var check = await CheckUpdateAsync(profile, dir, settings.Build, cancellationToken).ConfigureAwait(false);
        if (check.State == UpdateState.NoBuild) { reporter.Warn($"{profile.DisplayName}: {check.Detail}."); return false; }
        if (check.State == UpdateState.UpToDate && !settings.Verify)
        {
            InstalledBuild.Pin(dir, settings.PinnedBuild);
            UpdateWatch.Forget(profile.Id);
            reporter.Info(check.Pinned ? PinnedText(profile) : $"{profile.DisplayName} is up to date{(check.Live is { } v ? $" ({v})" : "")}.");
            return true;
        }
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(dir)) { reporter.Warn($"{profile.DisplayName} is running; close it first."); return false; }
        if (!await access.EnsureAsync(profile.DisplayName, dir, reporter, cancellationToken).ConfigureAwait(false)) return false;

        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        if (await content.GetBuildAsync(profile.OfferId!, settings.Build, cancellationToken).ConfigureAwait(false) is not { } live)
        {
            reporter.Warn($"{profile.DisplayName}: EA no longer offers the build it stays at. The newest: snow download {profile.Id} --build {BuildChoice.Live}");
            return false;
        }

        if (!check.BaseUpToDate || settings.Verify)
        {
            var location = await content.GetDownloadUrlAsync(profile.OfferId!, live.BuildId, cancellationToken).ConfigureAwait(false);
            if (location is null) { reporter.Warn($"{profile.DisplayName}: no download URL."); return false; }
            var baseUpdate = check.State == UpdateState.Available && !check.BaseUpToDate;
            reporter.Info(baseUpdate
                ? $"Updating {profile.DisplayName}{(check.Installed is { } from && check.Live is { } to && from != to ? $" from {from} to {to}" : "")} ..."
                : $"Checking {profile.DisplayName}'s files ...");
            var all = await EntriesAsync(location.Url, cancellationToken).ConfigureAwait(false);
            var entries = Needed(all, dir);
            var before = InstalledBuild.Read(dir);
            var sameBuildUnfinished = before.Unfinished is not null && (before.BuildId is null || before.BuildId == live.BuildId);
            var newBuild = baseUpdate && before.BuildId != live.BuildId;
            var previous = newBuild
                ? await InstalledBuildEntriesAsync(content, profile, dir, live.BuildId, cancellationToken).ConfigureAwait(false)
                : null;
            if (newBuild || settings.Verify)
            {
                var manifest = await ManifestOfAsync(location.Url, all, dir, cancellationToken).ConfigureAwait(false);
                var older = previous ?? await OlderBuildsEntriesAsync(content, profile, !live.IsLive, cancellationToken).ConfigureAwait(false);
                InstalledBuild.Begin(dir, Work.Update);
                RemoveDropped(profile, dir, older, all, manifest, reporter);
                DlcsInBase.RemoveOldBf3Packs(profile, dir, all.Select(e => e.Name), reporter);
            }
            else InstalledBuild.Begin(dir, Work.Update);
            InstalledBuild.Pin(dir, settings.PinnedBuild);
            if (baseUpdate && !settings.Verify && !sameBuildUnfinished && previous is not null &&
                ChangedBetweenBuilds(entries, previous, name => File.Exists(HostPath.Combine(dir, name))) is var changed)
            {
                reporter.Info($"{changed.Count} of {entries.Count} files changed since your build; the rest stay as they are.");
                entries = changed;
            }
            var result = await new GameDownloader(location.Url, throttle: throttle) { Concurrency = settings.Jobs, Resume = true, VerifyExisting = settings.Verify || baseUpdate }
                .DownloadAsync(entries, dir, progress, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                reporter.Warn($"{result.Failures.Count} file(s) failed:");
                foreach (var (file, err) in result.Failures.Take(10)) reporter.Warn($"  {file}: {err}");
                return false;
            }
            InstalledBuild.Record(dir, live.BuildId, live.GameVersion);
            reporter.Info($"{profile.DisplayName}: {result.Downloaded} file(s) downloaded ({DiskSpace.Human(result.BytesDownloaded)}), {result.Skipped} unchanged.");
            if (newBuild) await DlcsInBase.ApplyAsync(sal, profile, dir, reporter, cancellationToken).ConfigureAwait(false);
        }

        var dlcUpdates = check.Dlcs.Where(d => !d.InBaseOf(dir)).ToList();
        if (dlcUpdates.Count > 0)
        {
            InstalledBuild.Begin(dir, Work.Update);
            foreach (var dlc in dlcUpdates)
            {
                reporter.Info($"Updating {dlc.Dlc.Name} ...");
                if (await downloader.DownloadAsync(content, dlc.Dlc.OfferId, dlc.Dlc.Name, dlc.Dir, new DownloadSettings(Jobs: settings.Jobs, Verify: true),
                        reporter, progress, cancellationToken, build => InstalledBuild.RecordDlc(dir, dlc.Dlc.OfferId, build.BuildId)).ConfigureAwait(false) is null)
                    return false;
            }
            InstalledBuild.Finish(dir);
        }

        UpdateWatch.Forget(profile.Id);
        reporter.Info(check.Pinned ? PinnedText(profile) : $"{profile.DisplayName} is up to date{(live.GameVersion is { } version ? $" ({version})" : "")}.");
        return true;
    }

    public async Task<bool> RepairAsync(GameProfile profile, string dir, IReporter reporter,
        IProgress<DownloadStats>? progress = null, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(profile.Id);
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(dir)) { reporter.Warn($"{profile.DisplayName} is running; close it first."); return false; }
        if (!await UpdateGameAsync(profile, dir, new DownloadSettings(Verify: true), reporter, progress, cancellationToken).ConfigureAwait(false))
            return false;

        using (var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false))
        {
            var content = new ContentService(sal);
            await DlcsInBase.ApplyAsync(sal, profile, dir, reporter, cancellationToken).ConfigureAwait(false);
            var dlcs = (await LibraryService.FindDlcsAsync(sal, profile, dir, cancellationToken).ConfigureAwait(false)).Where(d => d.Installed && !d.InBase).ToList();
            if (dlcs.Count > 0) InstalledBuild.Begin(dir, Work.Update);
            foreach (var dlc in dlcs)
            {
                reporter.Info($"Checking {dlc.Dlc.Name} ...");
                if (await downloader.DownloadAsync(content, dlc.Dlc.OfferId, dlc.Dlc.Name, dlc.Dir, new DownloadSettings(Verify: true, Build: InstalledBuild.Pinned(dir) is null ? null : InstalledBuild.ReadDlc(dir, dlc.Dlc.OfferId)), reporter, progress, cancellationToken,
                        build => InstalledBuild.RecordDlc(dir, dlc.Dlc.OfferId, build.BuildId)).ConfigureAwait(false) is null)
                    return false;
            }
            InstalledBuild.Finish(dir);
        }

        reporter.Info("Setting it up again (license, PunkBuster, DXVK) ...");
        if (!await setup.SetupAsync(profile, dir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        reporter.Info($"{profile.DisplayName} is repaired.");
        return true;
    }

    private async Task<InstallerManifest?> ManifestOfAsync(string url, IReadOnlyList<Snow.Content.Download.ZipEntry> build, string dir, CancellationToken cancellationToken)
    {
        if (build.FirstOrDefault(e => e.Name.Replace('\\', '/').Equals(InstallerManifest.RelativePath, StringComparison.OrdinalIgnoreCase)) is not { } entry)
            return InstallerManifest.Load(dir);
        var temp = Directory.CreateTempSubdirectory("snow-manifest-").FullName;
        try
        {
            var result = await new GameDownloader(url, throttle: throttle) { Concurrency = 1 }.DownloadAsync([entry], temp, null, cancellationToken).ConfigureAwait(false);
            if (!result.Success) throw new IOException($"EA's list of the new version couldn't be downloaded ({result.Failures[0].Error}); nothing was changed.");
            return InstallerManifest.Load(temp);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void RemoveDropped(GameProfile profile, string dir, IReadOnlyList<Snow.Content.Download.ZipEntry>? previous,
        IReadOnlyList<Snow.Content.Download.ZipEntry> next, InstallerManifest? manifest, IReporter reporter)
    {
        if (previous is null && manifest is not { DeleteWhenPatching.Count: > 0 })
        {
            reporter.Info($"{profile.DisplayName}: EA's older builds can't be read, so files the current build dropped stay.");
            return;
        }
        var dropped = DroppedFiles.Find(previous, next, manifest, manifest is { DeleteWhenPatching.Count: > 0 } ? DroppedFiles.OnDisk(dir) : []);
        var removed = DroppedFiles.Remove(dir, dropped, reporter);
        if (removed > 0) reporter.Info($"{profile.DisplayName}: removed {removed} file(s) the current build no longer has.");
    }

    private static async Task<List<Snow.Content.Download.ZipEntry>> NeededEntriesAsync(string url, string dir, GameProfile profile, CancellationToken cancellationToken) =>
        Needed(await EntriesAsync(url, cancellationToken).ConfigureAwait(false), dir);

    private static async Task<List<Snow.Content.Download.ZipEntry>> EntriesAsync(string url, CancellationToken cancellationToken) =>
        (await new RemoteZipArchive(url).ReadEntriesAsync(cancellationToken).ConfigureAwait(false)).Where(e => !e.IsDirectory).ToList();

    private static List<Snow.Content.Download.ZipEntry> Needed(List<Snow.Content.Download.ZipEntry> all, string dir)
    {
        var entries = all;
        if (LocaleFilter.Load(Path.Combine(dir, LocaleFilter.InstallerDataPath)) is { CanFilter: true } filter)
        {
            var languages = GameLanguage.IsRecorded(dir) ? GameLanguage.Installed(dir) : LanguagesOnDisk(filter, entries, dir);
            if (languages.Count > 0) entries = entries.Where(e => filter.Keep(e.Name, languages)).ToList();
        }
        if (InstallerManifest.Load(dir) is { KeepWhenPatching.Count: > 0 } manifest)
            entries = entries.Where(e => !(manifest.IsKeptWhenPatching(e.Name) && File.Exists(HostPath.Combine(dir, e.Name)))).ToList();
        return entries;
    }

    private static List<string> LanguagesOnDisk(LocaleFilter filter, IReadOnlyList<Snow.Content.Download.ZipEntry> entries, string dir)
    {
        var locales = filter.Locales.ToList();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var keepers = locales.Where(l => filter.Keep(entry.Name, [l])).ToList();
            if (keepers.Count == 0 || keepers.Count * 2 >= locales.Count || keepers.All(found.Contains)) continue;
            if (File.Exists(HostPath.Combine(dir, entry.Name))) found.UnionWith(keepers);
        }
        return found.ToList();
    }

    public async Task<UpdateChanges?> ChangesAsync(GameProfile profile, string dir, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(profile.Id);
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        if (await content.GetBuildAsync(profile.OfferId!, InstalledBuild.Pinned(dir), cancellationToken).ConfigureAwait(false) is not { } live) return null;
        if (await content.GetDownloadUrlAsync(profile.OfferId!, live.BuildId, cancellationToken).ConfigureAwait(false) is not { } location) return null;
        var entries = await NeededEntriesAsync(location.Url, dir, profile, cancellationToken).ConfigureAwait(false);
        return await InstalledBuildEntriesAsync(content, profile, dir, live.BuildId, cancellationToken).ConfigureAwait(false) is { } previous &&
               ChangedBetweenBuilds(entries, previous, name => File.Exists(HostPath.Combine(dir, name))) is var changed
            ? new UpdateChanges(changed.Select(e => (e.Name.Replace('\\', '/'), e.CompressedSize)).OrderBy(f => f.Item1, StringComparer.OrdinalIgnoreCase).ToList(), entries.Count)
            : null;
    }

    private const int OlderBuildsRead = 3;

    public static IReadOnlyList<GameBuild> OlderBuilds(IEnumerable<GameBuild> builds) =>
        builds.Where(b => !b.IsLive && !string.IsNullOrEmpty(b.BuildLiveDate)).OrderByDescending(b => b.BuildLiveDate, StringComparer.Ordinal).Take(OlderBuildsRead).ToList();

    private static async Task<List<Snow.Content.Download.ZipEntry>?> OlderBuildsEntriesAsync(ContentService content, GameProfile profile, bool withLive, CancellationToken cancellationToken)
    {
        List<Snow.Content.Download.ZipEntry>? found = null;
        try
        {
            var builds = await content.GetBuildsAsync(profile.OfferId!, cancellationToken).ConfigureAwait(false);
            foreach (var build in OlderBuilds(builds).Concat(builds.Where(b => withLive && b.IsLive)))
            {
                try
                {
                    if (await content.GetDownloadUrlAsync(profile.OfferId!, build.BuildId, cancellationToken).ConfigureAwait(false) is not { } location) continue;
                    (found ??= []).AddRange(await EntriesAsync(location.Url, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (Unreadable(ex) && !cancellationToken.IsCancellationRequested) { }
            }
        }
        catch (Exception ex) when (Unreadable(ex) && !cancellationToken.IsCancellationRequested) { }
        return found;
    }

    private static bool Unreadable(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException or System.Text.Json.JsonException
            or Snow.Content.Library.SalGraphQlException;

    private static async Task<List<Snow.Content.Download.ZipEntry>?> InstalledBuildEntriesAsync(ContentService content, GameProfile profile, string dir,
        string nextBuildId, CancellationToken cancellationToken)
    {
        try
        {
            var installed = InstalledBuild.Read(dir);
            var version = installed.Version ?? InstallerManifest.Load(dir)?.GameVersion;
            var builds = await content.GetBuildsAsync(profile.OfferId!, cancellationToken).ConfigureAwait(false);
            var old = installed.BuildId is { } id
                ? builds.FirstOrDefault(b => b.BuildId == id)
                : version is null ? null : builds.FirstOrDefault(b => b.BuildId != nextBuildId && string.Equals(b.GameVersion, version, StringComparison.OrdinalIgnoreCase));
            if (old is null) return null;
            var location = await content.GetDownloadUrlAsync(profile.OfferId!, old.BuildId, cancellationToken).ConfigureAwait(false);
            if (location is null) return null;
            return await EntriesAsync(location.Url, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or System.Text.Json.JsonException
                                       && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public static List<Snow.Content.Download.ZipEntry> ChangedBetweenBuilds(IEnumerable<Snow.Content.Download.ZipEntry> next,
        IEnumerable<Snow.Content.Download.ZipEntry> previous, Func<string, bool> existsLocally)
    {
        var before = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in previous) before[entry.Name.Replace('\\', '/')] = entry.Crc32;
        return next.Where(e => !before.TryGetValue(e.Name.Replace('\\', '/'), out var crc) || crc != e.Crc32 || !existsLocally(e.Name)).ToList();
    }

    private static bool SameSize(string dir, Snow.Content.Download.ZipEntry entry)
    {
        var file = new FileInfo(HostPath.Combine(dir, entry.Name));
        return file.Exists && file.Length == entry.UncompressedSize;
    }

    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}
