namespace Snow.Gui.Services;

public sealed class GameFolderQuestion(AppUi ui)
{
    private const string Continue = "Continue";

    public Task<bool> AskAsync(string name) => Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
    {
        ui.ShowWindow?.Invoke();
        return await ui.AskAsync($"Snow needs permission for {name}",
            $"The EA app locked some of {name}'s folders, so Snow can't change the files in them. " +
            "Windows asks for permission once, then Snow can update and repair the game.",
            new DialogChoice("Cancel"), new DialogChoice(Continue, Primary: true)) == Continue;
    });
}
