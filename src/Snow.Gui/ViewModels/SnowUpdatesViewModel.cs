using Avalonia.Threading;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class SnowUpdatesViewModel : ObservableObject
{
    private enum Step { Idle, Checking, Newest, Available, Updating, Installed, Failed }

    private readonly AppHost _host;
    private readonly AppUi _ui;
    private Step _step;
    private SnowRelease? _release;
    private string? _problem;

    public SnowUpdatesViewModel(AppHost host, AppUi ui)
    {
        _host = host;
        _ui = ui;
        ActionCommand = new Command(_ => UiTask.Run(ActAsync()), _ => !IsBusy);
        host.SnowUpdated += () => Show(Step.Installed);
        SelfUpdate.FoundNewer += Offer;
        if (SelfUpdate.Found is { } found) Offer(found);
    }

    private void Offer(SnowRelease release)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Offer(release)); return; }
        if (_step is not (Step.Idle or Step.Newest or Step.Failed)) return;
        _release = release;
        Show(Step.Available);
    }

    public string Version { get; } = $"Snow {SelfUpdate.CurrentText}";

    public Command ActionCommand { get; }

    public bool IsBusy => _step is Step.Checking or Step.Updating;

    public string Status => _step switch
    {
        Step.Checking => "Checking for a new Snow …",
        Step.Newest => "You have the newest Snow.",
        Step.Available when SelfUpdate.IsPackaged => $"Snow {_release!.Version.ToString(3)} is out. Update opens it in your software installer.",
        Step.Available => $"Snow {_release!.Version.ToString(3)} is out.",
        Step.Updating => "Downloading and installing …",
        Step.Installed => "A new Snow is installed. Restart Snow to use it.",
        Step.Failed => _problem ?? "Something went wrong.",
        _ => "Snow checks for a new version on its own, too.",
    };

    public string ActionText => _step switch
    {
        Step.Available => "Update",
        Step.Installed => "Restart Snow",
        _ => "Check for updates",
    };

    private async Task ActAsync()
    {
        switch (_step)
        {
            case Step.Available when _release is { } release: await UpdateAsync(release); break;
            case Step.Installed: await RestartAsync(); break;
            default: await CheckAsync(); break;
        }
    }

    private async Task CheckAsync()
    {
        Show(Step.Checking);
        try
        {
            _release = await Task.Run(() => SelfUpdate.CheckAsync());
            Show(_release is null ? Step.Newest : Step.Available);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            Fail($"Couldn't check for a new Snow: {ex.Message}");
        }
    }

    private async Task UpdateAsync(SnowRelease release)
    {
        if (_host.Host?.Playing is not null || _host.Jobs.Any(j => j.State is JobState.Running or JobState.Queued))
        {
            var go = await _ui.AskAsync("Update Snow now?",
                "A game or a download is running. Installing works, but Snow only restarts when you say so, so nothing stops now.",
                new DialogChoice("Not now"), new DialogChoice("Update", Primary: true));
            if (go != "Update") return;
        }
        Show(Step.Updating);
        var reporter = new UpdateReporter();
        var installed = await Task.Run(() => SelfUpdate.ApplyAsync(release, reporter));
        if (installed) Show(Step.Installed);
        else if (SelfUpdate.IsPackaged && reporter.LastWarning is null) Show(Step.Idle);
        else Fail(reporter.LastWarning ?? "Snow couldn't be updated.");
    }

    private async Task RestartAsync()
    {
        if (_host.Host?.Playing is { } game)
        {
            var go = await _ui.AskAsync("Restart Snow now?",
                $"{game.DisplayName} keeps running, but Snow's Battlelog buttons and friends pause until Snow is back.",
                new DialogChoice("Later"), new DialogChoice("Restart", Primary: true));
            if (go != "Restart") return;
        }
        if (Avalonia.Application.Current is App app && !await app.RestartAsync()) Fail("Snow couldn't start its new version. Start it from your app menu.");
    }

    private void Fail(string problem)
    {
        _problem = problem;
        Show(Step.Failed);
    }

    private void Show(Step step)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Show(step)); return; }
        _step = step;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(IsBusy));
        ActionCommand.Refresh();
    }

    private sealed class UpdateReporter : IReporter
    {
        public string? LastWarning { get; private set; }

        public void Info(string message) { }

        public void Warn(string message) => LastWarning = message;
    }
}
