using Snow.Core.Platform;

namespace Snow.App;

public static class PrefixLeftovers
{
    private static readonly TimeSpan SettleFor = TimeSpan.FromSeconds(10);
    private const string StopAndStart = "Stop them and start";

    public static async Task<bool> ReadyAsync(string gameName, string? gameDir, IReporter reporter, CancellationToken cancellationToken)
    {
        if (!Wine.IsNeeded || Wine.Config.Runner != WineRunner.Umu || !Wine.PrefixExists) return true;
        var prefix = Wine.Prefix;
        var use = PrefixProcesses.Inspect(prefix, gameDir);
        var deadline = DateTime.UtcNow + SettleFor;
        while (use.Leftovers.Count > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            use = PrefixProcesses.Inspect(prefix, gameDir);
        }
        if (use.IsFree || use.GameItself) return true;

        if (use.Programs.Count > 0)
        {
            reporter.Warn($"{string.Join(", ", use.Programs)} {(use.Programs.Count == 1 ? "is" : "are")} still running in the same Wine prefix, and {gameName} only starts once {(use.Programs.Count == 1 ? "it closes" : "they close")}. Close {(use.Programs.Count == 1 ? "it" : "them")} first.");
            return false;
        }

        var question = $"{use.Leftovers.Count} Wine process(es) from an earlier run are still open in this prefix, and {gameName} would wait for them. Stop them and start?";
        if (reporter is IAskingReporter { CanAsk: true } asker)
        {
            if (await asker.AskAsync(question, [StopAndStart, "Cancel"], cancellationToken).ConfigureAwait(false) != StopAndStart) return false;
        }
        else
        {
            reporter.Warn($"{use.Leftovers.Count} Wine process(es) from an earlier run are still open in {prefix} (process {string.Join(", ", use.Leftovers.Take(5))}); {gameName} waits for them. Stop them or start it from Snow's app.");
            return false;
        }

        PrefixProcesses.Stop(use.Leftovers);
        var gone = DateTime.UtcNow + SettleFor;
        while (DateTime.UtcNow < gone && !PrefixProcesses.Inspect(prefix, gameDir).IsFree)
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        reporter.Info("Stopped the leftover Wine processes.");
        return true;
    }
}
