using Snow.App;

namespace Snow.Gui.Services;

public sealed class EaStubQuestion(AppUi ui, ISettingsStore settingsStore, GuiReporter reporter)
{
    private const string FixIt = "Fix it";
    private const string StartAnyway = "Start anyway";

    public static bool Needed(string gameId) =>
        gameId is not ("bf3" or "vu") && SystemFixes.EaStubMissing && !Environment.IsPrivilegedProcess;

    public async Task<bool> ReadyAsync(string gameId, string name)
    {
        if (!Needed(gameId) || settingsStore.Load().EaStubHintDismissed) return true;
        ui.ShowWindow?.Invoke();
        var answer = await ui.AskAsync("The EA app would open",
            $"{name} looks for the EA app and starts it instead of talking to Snow. Snow can point your games at itself, " +
            "so they start without the EA app; Windows asks for admin rights once. Undo it any time with: snow stub-ea off",
            new DialogChoice("Cancel"), new DialogChoice(StartAnyway), new DialogChoice(FixIt, Primary: true));
        switch (answer)
        {
            case FixIt:
                if (await SystemFixes.ApplyEaStubAsync() is { } problem)
                {
                    reporter.Warn($"The EA app is still set to start with your games: {problem}");
                    return false;
                }
                reporter.Info("Games now start without the EA app.");
                return true;
            case StartAnyway:
                return true;
            default:
                return false;
        }
    }
}
