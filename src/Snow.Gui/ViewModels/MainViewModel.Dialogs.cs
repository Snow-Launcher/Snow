using Avalonia.Threading;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class MainViewModel
{
    private async Task OfferPingFixAsync()
    {
        if (_pingOffered || !SystemFixes.CanAsk || SystemFixes.PingWorks || _settingsStore.Load().PingHintDismissed) return;
        if (!Library.OwnedGameIds.Any(GameResolver.HasBattlelogJoin)) return;
        _pingOffered = true;
        await _windowOpened.Task;
        var answer = await AskAsync("In-game ping doesn't work on this system",
            "Battlefield measures your ping to servers, but this system only lets programs with admin rights ping. " +
            "Snow can allow pings for everyone; it asks for your password once. You can undo it in Settings → Battlefield.",
            [new DialogChoice("Don't ask again"), new DialogChoice("Not now"), new DialogChoice("Fix it", Primary: true)]);
        if (answer == "Don't ask again") _settingsStore.Update(s => s with { PingHintDismissed = true });
        else if (answer == "Fix it")
        {
            if (await SystemFixes.SetPingAsync(true)) ShowStatus(new StatusMessage("In-game ping fixed: restart a running game to see it.", false, DateTime.Now));
        }
    }

    private bool _eaStubOffered;

    private async Task OfferEaStubAsync()
    {
        if (_eaStubOffered || !SystemFixes.EaStubMissing || _settingsStore.Load().EaStubHintDismissed) return;
        if (Program.StartLink is { } link && (Program.IsLaunchLink(link) || Snow.Core.Platform.DiscordLaunchScheme.IsLink(link))) return;
        if (Library.OwnedGameIds.Count == 0) return;
        _eaStubOffered = true;
        await _windowOpened.Task;
        var answer = await AskAsync("Games would open the EA app",
            "Your games look for the EA app and start it instead of talking to Snow. Snow can point them at itself, " +
            "so they launch without the EA app; Windows asks for admin rights once. Undo it any time with: snow stub-ea off",
            [new DialogChoice("Don't ask again"), new DialogChoice("Not now"), new DialogChoice("Fix it", Primary: true)]);
        if (answer == "Don't ask again") _settingsStore.Update(s => s with { EaStubHintDismissed = true });
        else if (answer == "Fix it")
        {
            ShowStatus(await SystemFixes.ApplyEaStubAsync() is { } problem
                ? new StatusMessage($"The EA app is still set to start with your games: {problem}", true, DateTime.Now)
                : new StatusMessage("Games now launch without the EA app.", false, DateTime.Now));
        }
    }

    public DialogViewModel? Dialog { get => _dialog; private set { if (Set(ref _dialog, value)) OnPropertyChanged(nameof(HasDialog)); } }

    public bool HasDialog => Dialog is not null;

    private InstallDialogViewModel? _installDialog;

    public InstallDialogViewModel? InstallDialog
    {
        get => _installDialog;
        private set { if (Set(ref _installDialog, value)) OnPropertyChanged(nameof(HasInstallDialog)); }
    }

    public bool HasInstallDialog => InstallDialog is not null;



    private async Task<string?> AskAsync(string title, string text, IReadOnlyList<DialogChoice> choices)
    {
        var dialog = new DialogViewModel(title, text, choices);
        await ShowInTurnAsync(dialog);
        return await dialog.Answer;
    }

    private async Task<(string? Choice, string Text)> AskTextAsync(string title, string text, DialogInput field, IReadOnlyList<DialogChoice> choices)
    {
        var dialog = new DialogViewModel(title, text, choices, field);
        await ShowInTurnAsync(dialog);
        return (await dialog.Answer, dialog.Input);
    }

    private CoopDialogViewModel? _coopDialog;

    public CoopDialogViewModel? CoopDialog
    {
        get => _coopDialog;
        private set { if (Set(ref _coopDialog, value)) OnPropertyChanged(nameof(HasCoopDialog)); }
    }

    public bool HasCoopDialog => CoopDialog is not null;

    private async Task<CoopChoice?> AskCoopAsync(CoopDialogViewModel dialog)
    {
        await ShowInTurnAsync(dialog.Answer, () => CoopDialog = dialog, () => { if (CoopDialog == dialog) CoopDialog = null; });
        return await dialog.Answer;
    }

    private async Task<bool> AskInstallAsync(InstallDialogViewModel dialog)
    {
        await ShowInTurnAsync(dialog.Answer, () => InstallDialog = dialog, () => { if (InstallDialog == dialog) InstallDialog = null; });
        return await dialog.Answer;
    }

    private Task ShowInTurnAsync(DialogViewModel dialog) =>
        ShowInTurnAsync(dialog.Answer, () => Dialog = dialog, () => { if (Dialog == dialog) Dialog = null; });

    private async Task ShowInTurnAsync(Task answer, Action show, Action hide)
    {
        var before = _dialogsBefore;
        _dialogsBefore = answer.ContinueWith(_ => { }, TaskScheduler.Default);
        await before;
        show();
        _ = answer.ContinueWith(_ => Dispatcher.UIThread.Post(hide), TaskScheduler.Default);
    }
}
