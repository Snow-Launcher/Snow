using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class ServersViewModel
{
    private async Task JoinAsync(bool spectate)
    {
        if (Selected?.Server is not { } s) return;
        if (JoiningSelected && _join.IsQueued && !spectate) { _join.CancelCommand.Execute(null); return; }
        if (!await _mapCheck.ConfirmAsync(s.Game, s.Id, s.Map, s.MapLabel)) return;
        var (go, password) = await _passwords.AskAsync(s.Game, s.Id, s.DisplayName, s.Password);
        if (!go) return;
        await _join.RunAsync(spectate ? "Getting ready to spectate" : "Getting ready to join", s.DisplayName, waiting: () => WaitingOn(s.Id), join: async (say, ct) =>
        {
            var profile = s.Game == "vu" ? null : await _resolver.ResolveAsync(s.Game, null, ct);
            return await _host.JoinAsync(profile, s.Game, ServerBrowser.IsGatewayGame(s.Game) ? s.GameId ?? s.Id : s.Id, spectate: spectate, cancellationToken: ct, reporter: say, password: password);
        }, window: s.Game != "vu");
    }

    private int? WaitingOn(string guid) =>
        _all.FirstOrDefault(i => string.Equals(i.Server.Id, guid, StringComparison.OrdinalIgnoreCase))?.Server.Queue;

    private void ToggleFavorite()
    {
        if (Selected is not { } sel) return;
        if (sel.IsFavorite) ServerBookmarks.RemoveFavorite(sel.Server.Game, sel.Server.Id);
        else ServerBookmarks.AddFavorite(sel.Server.Game, sel.Server.Id, sel.Name);
        sel.IsFavorite = !sel.IsFavorite;
        OnPropertyChanged(nameof(FavoriteText));
        OnPropertyChanged(nameof(FavoritesCount));
    }


    private void OpenBattlelog()
    {
        if (Selected?.Server is not { Guid: not null } s || !ServerBrowser.HasBattlelogPage(s.Game)) return;
        OpenUrl($"https://battlelog.battlefield.com/{s.Game}/servers/show/pc/{s.Guid}/");
    }

    private static void OpenUrl(string? url) => Links.Open(url);

    private async Task JoinPlayerAsync(GameServer server, string name, string? knownPersonaId = null)
    {
        if (!await _mapCheck.ConfirmAsync(server.Game, server.Id, server.Map, server.MapLabel)) return;
        var (go, password) = await _passwords.AskAsync(server.Game, server.Id, server.DisplayName, server.Password);
        if (!go) return;
        if (server.Game == "vu")
        {
            await _join.RunAsync($"Joining {name}'s server", server.DisplayName, (say, ct) => _host.JoinAsync(null, "vu", server.Id, cancellationToken: ct, reporter: say, password: password),
                window: false);
            return;
        }
        await _join.RunAsync(knownPersonaId is { Length: > 0 } ? $"Joining {name}'s squad" : $"Finding {name} on Battlelog", server.DisplayName, waiting: () => WaitingOn(server.Id), join: async (say, ct) =>
        {
            var profile = await _resolver.ResolveAsync(server.Game, null, ct);
            var personaId = knownPersonaId is { Length: > 0 } ? knownPersonaId : await RosterPersonaAsync(server, name);
            if (personaId is { Length: > 0 })
            {
                _join.Step($"Joining {name}'s squad", "Anywhere on the server if their squad is full.");
                return await _host.JoinAsync(profile, server.Game, server.Id, personaId, cancellationToken: ct, reporter: say, password: password);
            }
            var found = await FindPlayerAsync(server.Game, name, ct);
            _join.Step(found is { PersonaId.Length: > 0 } ? $"Joining {name}'s squad" : $"Joining {name}'s server",
                found is { PersonaId.Length: > 0 } ? "Anywhere on the server if their squad is full." : "Battlelog doesn't show their squad right now.");
            var samePlace = found is null || string.Equals(found.Guid, server.Id, StringComparison.OrdinalIgnoreCase);
            return await _host.JoinAsync(profile, server.Game, found?.Guid ?? server.Id, found?.PersonaId, cancellationToken: ct, reporter: say,
                password: samePlace ? password : null);
        });
    }

    private static readonly TimeSpan[] FindPlayerBackoff = [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    private async Task<string?> RosterPersonaAsync(GameServer server, string name) =>
        ServerBrowser.HasBattlelogPage(server.Game) && (await _cache.GetRosterAsync(server)).Find(name) is { PersonaId: { Length: > 0 } id } ? id : null;

    private async Task<Snow.Core.Battlelog.BattlelogPresence.PlayingServer?> FindPlayerAsync(string game, string name, CancellationToken ct)
    {
        var found = await _browser.FindPlayerAsync(game, name, ct);
        foreach (var wait in FindPlayerBackoff)
        {
            if (found is not null) break;
            await Task.Delay(wait, ct);
            found = await _browser.FindPlayerAsync(game, name, ct);
        }
        return found;
    }
}
