using Snow.Activation;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class GameSetup(IWineEnvironment wine, PrefixSetup prefix, Dxvk dxvk, InstallLocator locator, ISettingsStore settingsStore,
    ActivationService activation, PunkBusterSetup punkBuster)
{
    public async Task<bool> SetupAsync(GameProfile profile, string dir, IReporter reporter, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(profile.Id);
        reporter.Info($"Setting up {profile.DisplayName} in {dir} ...");
        if (wine.IsNeeded)
        {
            if (!await prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;
            if (dxvk.IsNeeded)
            {
                reporter.Info($"Installing DXVK {Dxvk.Version} into the prefix ...");
                try { await dxvk.InstallAsync(cancellationToken).ConfigureAwait(false); }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { reporter.Warn($"DXVK install failed: {ex.Message}"); return false; }
            }
        }

        if (locator.LocateRegistered(profile) is { } registered &&
            string.Equals(Path.TrimEndingDirectorySeparator(registered.InstallDir), Path.TrimEndingDirectorySeparator(dir),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            reporter.Info("Already registered (touchup done).");
        else if (settingsStore.Load().LanguageFor(profile, dir) is var locale &&
                 GameTouchup.Resolve(dir, locale) is not null && !await RunTouchupAsync(dir, locale, reporter, cancellationToken).ConfigureAwait(false))
            return false;

        if (LicenseClient.DetectState(dir) != OoaState.Disabled &&
            await activation.ActivateAsync(profile.ContentId, dir, force: false, reporter, cancellationToken).ConfigureAwait(false)
                == ActivationOutcome.Failed)
            return false;

        if (PunkBuster.Abbreviation(profile.Id) is not null && PunkBuster.BundledServiceInstaller(dir) is not null &&
            !await punkBuster.RunAsync(new[] { (profile, dir) }, reporter, cancellationToken).ConfigureAwait(false))
            reporter.Warn($"PunkBuster isn't set up; servers will kick you. Set the game up again (Repair in the app, or snow punkbuster {profile.Id}).");

        reporter.Info($"{profile.DisplayName} is ready to play.");
        return true;
    }

    public static async Task<bool> RunTouchupAsync(string dir, string locale, IReporter reporter, CancellationToken cancellationToken = default)
    {
        var command = GameTouchup.Resolve(dir, locale);
        if (command is null)
        {
            reporter.Warn($"No touchup manifest (__Installer/installerdata.xml) found in {dir}.");
            return false;
        }
        reporter.Info($"Touchup for {dir}:");
        reporter.Info($"  exe : {command.ExecutablePath}");
        reporter.Info($"  args: {command.Arguments}");
        reporter.Info(OperatingSystem.IsWindows() ? "Running touchup (a UAC prompt will appear) ..." : "Running touchup in the Wine prefix ...");
        try
        {
            if (Snow.Core.Platform.Wine.IsNeeded)
            {
                Snow.Core.Platform.Wine.EnsureResProtocol();
                GameUninstall.ForgetGameExplorerEntries(new Snow.Core.Platform.WineMachineRegistry(), Snow.Core.Platform.Wine.ToWindowsPath(dir));
            }
            var code = await RunTouchupStepAsync(
                () => GameTouchup.RunAsync(dir, locale, cancellationToken, onStep: step => reporter.Info("  " + step)), reporter, cancellationToken).ConfigureAwait(false);
            if (code == 0) { reporter.Info("Touchup completed. The game is registered."); return true; }
            reporter.Warn($"Touchup exited with code {code}.");
            return false;
        }
        catch (TouchupStuckException ex)
        {
            reporter.Warn(ex.Message);
            if (ex is not TouchupStillRunningException)
                reporter.Warn($"It got stuck {TouchupAttempts} times. Run it again: snow touchup \"{dir}\"   (or snow setup)");
            return false;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"Touchup failed: {ex.Message}");
            return false;
        }
    }

    public const int TouchupAttempts = 2;

    public static async Task<int> RunTouchupStepAsync(Func<Task<int>> run, IReporter reporter, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await run().ConfigureAwait(false);
            }
            catch (TouchupStuckException ex) when (ex is not TouchupStillRunningException && attempt < TouchupAttempts && !cancellationToken.IsCancellationRequested)
            {
                reporter.Warn(ex.Message);
                reporter.Info($"Running the installer step again (attempt {attempt + 1} of {TouchupAttempts}) ...");
            }
        }
    }
}
