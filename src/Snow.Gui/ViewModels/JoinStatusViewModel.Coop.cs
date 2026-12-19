using Snow.App;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class JoinStatusViewModel
{
    public async Task RunCoopAsync(GameProfile bf3, string what, Func<IReporter, CancellationToken, Task<bool>> start)
    {
        if (IsQueued && await _ui.AskAsync("Leave your queue?",
                $"You're waiting in the queue for {Server ?? "a server"}{(_position is { } p ? $" (position {p})" : "")}. Starting co-op gives that place up.",
                new DialogChoice("Stay in the queue"), new DialogChoice("Leave and start co-op", Primary: true)) != "Leave and start co-op") return;
        TryCancel(_join);
        TryCancel(_follow);
        using var cancel = new CancellationTokenSource();
        _join = cancel;
        BeginCoop(what);
        UiTask.Run(LoadCoverAsync(bf3.Id));
        var since = DateTimeOffset.UtcNow.AddSeconds(-5);
        bool ok;
        try { ok = await start(_reporter.Background, cancel.Token); }
        catch (OperationCanceledException) { ok = false; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            ok = false;
            if (_join == cancel) Fail(ex.Message);
        }
        if (_join != cancel) return;
        _join = null;
        if (cancel.IsCancellationRequested) { Close(); return; }
        if (!ok) { if (!IsFailed) Fail(_reporter.LastWarning ?? "Co-op didn't start."); return; }
        Advance(_start!);
        UiTask.Run(FollowCoopAsync(bf3, since));
    }

    private void BeginCoop(string what)
    {
        _hide?.Stop();
        _coop = true;
        _queued = false;
        _position = null;
        _total = null;
        Steps.Clear();
        _reserve = _queue = _connect = null;
        Steps.Add(_find = new JoinStep("Starting co-op on Battlelog") { State = StepState.Current });
        Steps.Add(_start = new JoinStep("Starting the game"));
        Steps.Add(_partner = new JoinStep("Looking for a co-op partner") { Detail = "The game stays hidden until a match is found" });
        Steps.Add(_load = new JoinStep("Loading the level"));
        Steps.Add(_play = new JoinStep("In game"));
        Heading = "Co-op";
        ServerGuid = null;
        Server = what;
        Cover = null;
        _game = null;
        IsVisible = true;
        Changed();
    }

    private async Task FollowCoopAsync(GameProfile bf3, DateTimeOffset since)
    {
        TryCancel(_follow);
        using var follow = _follow = new CancellationTokenSource();
        var token = follow.Token;
        try
        {
            var exe = _locator.Locate(bf3, null)?.ExecutablePath;
            bool Running() => exe is null || GameLauncher.IsRunning(exe);
            GameStatus? Fresh(GameStatus? status) => status is not null && status.At >= since ? status : null;
            var deadline = DateTime.UtcNow.AddMinutes(2);
            while (!Running())
            {
                if (DateTime.UtcNow > deadline) { Fail("The game didn't start."); return; }
                await Task.Delay(1000, token);
            }
            while (true)
            {
                if (!Running()) { Fail(Fresh(_host.GameError(bf3.Id))?.Error ?? "The game closed."); return; }
                var status = Fresh(_host.GameStatus(bf3.Id));
                if (status?.Error is { } error) { Fail(error); return; }
                if (status?.IsPlaying == true) break;
                if (status?.IsLoading == true) { if (!_load!.IsCurrent) Advance(_load); }
                else if (status?.IsMatchmaking == true && !_partner!.IsCurrent && !_load!.IsCurrent) Advance(_partner);
                await Task.Delay(500, token);
            }
            ShowInGame();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_follow == follow) _follow = null;
        }
    }
}
