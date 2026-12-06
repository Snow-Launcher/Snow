using Snow.Content.Install;
using Snow.Core.Game;

namespace Snow.App;

public sealed class PunkBusterSetup(PunkBuster punkBuster)
{
    public async Task<bool> RunAsync(IReadOnlyList<(GameProfile Profile, string Dir)> games, IReporter reporter,
        CancellationToken cancellationToken = default)
    {
        reporter.Info($"PunkBuster for {string.Join(", ", games.Select(g => g.Profile.DisplayName))}.");
        reporter.Info($"  Installing it means you accept its license: {PunkBuster.EulaUrl}");
        try
        {
            if (!punkBuster.ServicesInstalled)
            {
                var pbsvc = games.Select(g => PunkBuster.BundledServiceInstaller(g.Dir)).FirstOrDefault(p => p is not null);
                if (pbsvc is null)
                {
                    reporter.Warn("  No PunkBuster service installer found (the games' __Installer/punkbuster/redist/pbsvc.exe).");
                    return false;
                }
                reporter.Info(OperatingSystem.IsWindows()
                    ? "  Installing the PunkBuster services (a UAC prompt will appear) ..."
                    : "  Installing the PunkBuster services ...");
                var installed = await punkBuster.InstallServicesAsync(pbsvc, cancellationToken).ConfigureAwait(false);
                if (!punkBuster.ServicesInstalled)
                {
                    reporter.Warn(installed is null
                        ? $"  The PunkBuster service installer didn't finish within {Minutes(PunkBuster.ServicesWithin)} and was stopped; it may have been waiting on a message nobody could see. Run the PunkBuster setup again."
                        : "  The PunkBuster services didn't install.");
                    return false;
                }
            }
            reporter.Info("  Updating PunkBuster (EvenBalance's updater shows a small window while it works) ...");
            var code = await punkBuster.UpdateAsync(
                games.Select(g => (PunkBuster.Abbreviation(g.Profile.Id)!, g.Dir)), cancellationToken).ConfigureAwait(false);
            var missing = games.Where(g => !PunkBuster.ClientInstalled(g.Dir)).ToList();
            foreach (var g in missing)
                reporter.Warn(code is null
                    ? $"  {g.Profile.DisplayName}: EvenBalance's updater didn't finish within {Minutes(PunkBuster.UpdateWithin)} and was stopped. Run the PunkBuster setup again."
                    : $"  {g.Profile.DisplayName}: the PunkBuster update didn't finish (pbsetup exit code {code}).");
            if (missing.Count == 0) reporter.Info("  PunkBuster is up to date.");
            return missing.Count == 0;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"  PunkBuster setup failed: {ex.Message}");
            return false;
        }
    }

    private static string Minutes(TimeSpan span) => span.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " minutes";
}
