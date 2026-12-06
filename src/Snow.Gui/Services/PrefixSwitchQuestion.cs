using Microsoft.Extensions.DependencyInjection;
using Snow.App;
using Snow.Core.Game;
using Snow.Core.Platform;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class PrefixSwitchQuestion(IServiceProvider services, AppUi ui, AppHost host, GuiReporter reporter)
{
    private const string SetUp = "Switch and set up";
    private const string SwitchOnly = "Switch only";

    public async Task<bool> ChangeAsync(WineSetup setup, Func<WineSetup, bool> change, SwitchQuestion? confirm = null)
    {
        var file = Path.Combine(Path.GetTempPath(), "snow-wine-preview-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var preview = setup.Preview(file);
            if (!change(preview)) return false;
            var affected = Affected(setup, preview);
            if (affected.Count == 0)
            {
                if (confirm is not null &&
                    await ui.AskAsync(confirm.Title, confirm.Text, new DialogChoice("Cancel"), new DialogChoice(SwitchQuestion.Switch, Primary: true)) != SwitchQuestion.Switch)
                    return false;
                return change(setup);
            }

            var answer = await ui.AskAsync(Title(affected, preview), Text(affected),
                new DialogChoice("Cancel"), new DialogChoice(SwitchOnly), new DialogChoice(SetUp, Primary: true));
            if (answer is not (SetUp or SwitchOnly)) return false;
            var changed = change(setup);
            if (answer == SetUp) QueueSetup(affected);
            return changed;
        }
        finally
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public async Task ResetAsync(WineSetup setup, string? gameId)
    {
        var prefix = setup.Effective(gameId).Prefix;
        var installed = services.GetRequiredService<LibraryViewModel>().Installed;
        var games = installed.Where(i => SamePath(setup.Effective(i.Profile.Id).Prefix, prefix)).ToList();
        var playing = host.Sessions.Select(s => s.Game.Id == "vu" ? "bf3" : s.Game.Id)
            .Where(id => games.Any(g => g.Profile.Id == id) || SamePath(setup.Effective(id).Prefix, prefix)).ToList();
        if (playing.Count > 0)
        {
            await ui.AskAsync("Close the game first", "A game is running in this prefix. Close it, then reset the prefix.", new DialogChoice("OK", Primary: true));
            return;
        }
        if (PrefixReset.Problem(prefix, installed.Select(i => (LibraryViewModel.CleanName(i.Profile.DisplayName), i.InstallDir)),
                PrefixReset.ProcessesUsing(prefix)) is { } problem)
        {
            await ui.AskAsync("Can't reset this prefix", problem, new DialogChoice("OK", Primary: true));
            return;
        }

        var backup = PrefixReset.BackupPath(prefix, DateTime.Now);
        var names = games.Select(i => LibraryViewModel.CleanName(i.Profile.DisplayName)).ToList();
        var setUp = names.Count == 0 ? "No installed game uses it."
            : $"{string.Join(", ", names)} {(names.Count == 1 ? "is" : "are")} set up again there (license, registry entry, PunkBuster), a few minutes per game. The game files stay where they are.";
        var answer = await ui.AskAsync("Reset the prefix?",
            $"Snow moves {prefix} aside to {Path.GetFileName(backup)} and makes a new one. {setUp}\n\n" +
            "Saves and settings kept inside the prefix stay in the old folder. Delete it once everything works.",
            new DialogChoice("Cancel"), new DialogChoice("Reset", Primary: true));
        if (answer != "Reset") return;

        try { backup = PrefixReset.MoveAside(prefix, DateTime.Now); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reporter.Warn($"Couldn't move the prefix aside: {ex.Message}");
            return;
        }
        reporter.Info($"Prefix reset. The old one is at {backup}.");
        QueueSetup(games);
    }

    private List<GameInstall> Affected(WineSetup before, WineSetup after) =>
        services.GetRequiredService<LibraryViewModel>().Installed
            .Where(i => InstallLocator.HasSetupStep(i.Profile, i.InstallDir))
            .Where(i => after.Effective(i.Profile.Id).Prefix is var prefix &&
                        !SamePath(prefix, before.Effective(i.Profile.Id).Prefix) &&
                        !InstallLocator.IsRegisteredIn(prefix, i.Profile, i.InstallDir))
            .ToList();

    private static string Title(List<GameInstall> affected, WineSetup after)
    {
        var runners = affected.Select(i => after.Effective(i.Profile.Id).Runner).Distinct().ToList();
        return runners.Count == 1 ? $"Switch to {WineSetupViewModel.RunnerName(runners[0])}?" : "Change the Wine setup?";
    }

    private static string Text(List<GameInstall> affected)
    {
        var names = affected.Select(i => LibraryViewModel.CleanName(i.Profile.DisplayName)).ToList();
        var list = names.Count == 1 ? names[0] : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];
        var they = names.Count == 1 ? "It" : "They";
        return $"{list} would use a Wine prefix where {(names.Count == 1 ? "it isn't" : "they aren't")} set up: the license, registry entry and " +
               $"PunkBuster are in the one {(names.Count == 1 ? "it uses" : "they use")} now. {they} may not start until {(names.Count == 1 ? "it's" : "they're")} set up there.\n\n" +
               "Setting up takes a few minutes per game and may show installer windows. The game files stay where they are.";
    }

    private void QueueSetup(List<GameInstall> games)
    {
        if (host.Host is null)
        {
            reporter.Warn("Setup runs in the Snow started in a terminal (snow serve). Use: snow setup <game>");
            return;
        }
        foreach (var install in games)
            host.Queue(new DownloadJob { Kind = JobKind.Setup, Game = install.Profile.Id, Label = LibraryViewModel.CleanName(install.Profile.DisplayName) });
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);
}

public sealed record SwitchQuestion(string Title, string Text)
{
    public const string Switch = "Switch";
}
