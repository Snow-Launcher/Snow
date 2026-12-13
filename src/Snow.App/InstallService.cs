using Snow.Activation;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class InstallService
{
    private readonly SnowSession _session;
    private readonly IWineEnvironment _wine;
    private readonly InstallLocator _locator;
    private readonly PrefixSetup _prefix;
    private readonly ISettingsStore _settings;
    private readonly OfferDownloader _downloader;
    private readonly GameSetup _setup;
    private readonly GameFolderAccess _access;

    public InstallService(SnowSession session, IWineEnvironment wine, InstallLocator locator, PrefixSetup prefix, ISettingsStore settings,
        OfferDownloader downloader, GameSetup setup, GameFolderAccess access)
    {
        _access = access;
        _session = session;
        _wine = wine;
        _locator = locator;
        _prefix = prefix;
        _settings = settings;
        _downloader = downloader;
        _setup = setup;
    }

    public async Task<bool> InstallGameAsync(GameProfile profile, string? outDir, DownloadSettings settings, IReporter reporter,
        IProgress<DownloadStats>? progress = null, Action<string>? onlySetupFailed = null, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        var dir = Path.GetFullPath(outDir ?? _locator.DefaultDirectory(profile, _settings.Load().GamesDir));
        if (!await _access.EnsureAsync(profile.DisplayName, dir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (!await _prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;

        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        if (!settings.Partial)
        {
            settings = settings with { Build = settings.Build ?? InstalledBuild.Pinned(dir) };
            settings.Ledger?.Record(dir, [InstalledBuild.RecordPath]);
            InstalledBuild.Begin(dir, _locator.Validate(profile, dir) is null ? Work.Install : Work.Update);
            InstalledBuild.Pin(dir, settings.PinnedBuild);
        }
        if (settings.Languages is null && !settings.AllLanguages && !settings.Partial)
            settings = settings with { Languages = new[] { _settings.Load().WantedLanguage(profile.Id).Locale } };
        if (await _downloader.DownloadAsync(content, profile.OfferId!, profile.DisplayName, dir, settings, reporter, progress, cancellationToken)
                .ConfigureAwait(false) is null)
            return false;
        if (settings.Partial) return true;
        InstalledBuild.Finish(dir);
        if (settings.PinnedBuild is not null) reporter.Info(GameUpdates.PinnedText(profile));
        await DlcsInBase.ApplyAsync(sal, profile, dir, reporter, cancellationToken).ConfigureAwait(false);

        if (!await _setup.SetupAsync(profile, dir, reporter, cancellationToken).ConfigureAwait(false))
        {
            onlySetupFailed?.Invoke(dir);
            return false;
        }
        if (settings.WithDlcs)
            return await InstallDlcsAsync(profile, dir, null, settings with { Languages = null, Build = null }, reporter, progress, cancellationToken).ConfigureAwait(false);
        try
        {
            var missing = (await LibraryService.FindDlcsAsync(sal, profile, dir, cancellationToken).ConfigureAwait(false)).Count(d => !d.Installed);
            if (missing > 0) reporter.Info($"You own {missing} DLC(s) for it that aren't installed. Install them on its page in Snow, or: snow download {profile.Id} --dlc");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Looking for its DLCs", ex); }
        return true;
    }

    public async Task AddVeniceUnleashedAsync(bool repair, IReporter reporter, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(KnownGames.Bf3.Alias);
        if (VeniceUnleashed.IsInstalled && !repair) return;
        if (VeniceUnleashed.IsRunning) { reporter.Warn("Venice Unleashed is running, so Snow left it as it is."); return; }
        if (!await _prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return;
        reporter.Info($"{(repair && VeniceUnleashed.IsInstalled ? "Downloading Venice Unleashed again" : "Adding Venice Unleashed")} ({VeniceUnleashed.ClientDir}) ...");
        try
        {
            await VeniceUnleashed.InstallAsync(cancellationToken).ConfigureAwait(false);
            reporter.Info("Venice Unleashed is ready.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"Battlefield 3 is fine, but Venice Unleashed didn't install: {ex.Message}. Try again from BF3's Play menu.");
        }
    }

    public Task<bool> SetupAsync(GameProfile profile, string dir, IReporter reporter, CancellationToken cancellationToken = default) =>
        _setup.SetupAsync(profile, dir, reporter, cancellationToken);

    public async Task<bool> InstallDlcsAsync(GameProfile profile, string? gameDirArg, string? filter, DownloadSettings settings,
        IReporter reporter, IProgress<DownloadStats>? progress = null, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        var install = _locator.Locate(profile, gameDirArg);
        if (install is null)
        {
            reporter.Warn($"{profile.DisplayName} isn't installed. Download it first: snow download {profile.Id}");
            return false;
        }
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(install.InstallDir)) { reporter.Warn($"{profile.DisplayName} is running; close it first."); return false; }
        if (!await _access.EnsureAsync(profile.DisplayName, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (!await _prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;

        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var content = new ContentService(sal);
        var dlcs = await LibraryService.FindDlcsAsync(sal, profile, install.InstallDir, cancellationToken).ConfigureAwait(false);
        static string Loose(string? s) => (s ?? "").Replace(" ", "").Replace("-", "").ToLowerInvariant();
        var named = filter is null
            ? dlcs.Where(d => !d.Installed || settings.Verify).ToList()
            : dlcs.Where(d => Loose(d.Dlc.Name).Contains(Loose(filter)) || Loose(d.Dlc.GameSlug).Contains(Loose(filter))).ToList();
        var chosen = named.Where(d => !d.InBase).ToList();
        if (chosen.Count == 0 && named.Count > 0)
        {
            reporter.Info($"{string.Join(", ", named.Select(d => d.Dlc.Name))}: part of {profile.DisplayName} itself, nothing to download.");
            return true;
        }
        if (chosen.Count == 0)
        {
            if (filter is null) { reporter.Info($"All {dlcs.Count} owned {profile.DisplayName} DLC(s) are installed."); return true; }
            reporter.Warn($"No owned {profile.DisplayName} DLC matches '{filter}'. See: snow dlc {profile.Id}");
            return false;
        }

        var failed = 0;
        var locale = _settings.Load().LanguageFor(profile, install.InstallDir);
        foreach (var (dlc, dir, _) in chosen)
        {
            settings.Ledger?.Record(dir, [InstalledBuild.IncompleteFileName(dlc.OfferId)]);
            InstalledBuild.MarkDlcIncomplete(dir, dlc.OfferId, true);
            var files = await _downloader.DownloadAsync(content, dlc.OfferId, dlc.Name, dir, settings, reporter, progress, cancellationToken,
                build => InstalledBuild.RecordDlc(install.InstallDir, dlc.OfferId, build.BuildId)).ConfigureAwait(false);
            if (files is null) { failed++; continue; }
            InstalledBuild.MarkDlcIncomplete(dir, dlc.OfferId, false);
            if (settings.Partial) continue;
            foreach (var manifest in files.Where(f => f.EndsWith("__Installer/installerdata.xml", StringComparison.OrdinalIgnoreCase)))
            {
                if (GameTouchup.Resolve(dir, locale, manifest) is not { } touchup || !File.Exists(touchup.ExecutablePath)) continue;
                reporter.Info($"Running {dlc.Name}'s installer step ...");
                int code;
                try
                {
                    code = await GameSetup.RunTouchupStepAsync(
                        () => GameTouchup.RunAsync(dir, locale, cancellationToken, manifest, step => reporter.Info("  " + step)), reporter, cancellationToken).ConfigureAwait(false);
                }
                catch (TouchupStuckException ex) { reporter.Warn($"{dlc.Name}: {ex.Message}"); failed++; continue; }
                if (code != 0) { reporter.Warn($"{dlc.Name}: installer step exited with {code}."); failed++; }
            }
        }
        if (failed == 0) reporter.Info($"{chosen.Count} DLC(s) installed for {profile.DisplayName}.");
        else reporter.Warn($"{failed} of {chosen.Count} DLC(s) failed. Run the same command again to retry (finished files are kept).");
        return failed == 0;
    }

    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}
