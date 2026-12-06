using Snow.Core.Platform;

namespace Snow.App;

public sealed class PrefixSetup(IWineEnvironment wine)
{
    public async Task<bool> EnsureAsync(IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (!wine.IsNeeded) return true;
        if (Umu.IsNeeded)
        {
            reporter.Info($"Installing umu-launcher {Umu.Version} ...");
            try { await Umu.InstallAsync(cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                reporter.Warn($"Could not install umu-launcher: {ex.Message}");
                return false;
            }
        }
        if (wine.PrefixExists) return true;
        reporter.Info(wine.Runner == WineRunner.Umu
            ? $"Creating the prefix at {wine.Prefix} (one-time; umu first downloads GE-Proton and the Steam runtime, ~1 GB) ..."
            : $"Creating the Wine prefix at {wine.Prefix} (one-time, ~30 s) ...");
        if (await Task.Run(wine.EnsurePrefix, cancellationToken).ConfigureAwait(false)) return true;
        reporter.Warn(Snow.Core.Platform.Wine.PrefixProblem is { } problem
            ? $"Could not create the Wine prefix: {problem}"
            : "Could not create the Wine prefix. Try again; if it keeps failing, snow doctor in a terminal shows why.");
        return false;
    }
}
