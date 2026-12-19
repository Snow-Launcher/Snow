using Snow.App;

namespace Snow.Gui.ViewModels;

public sealed partial class ServersViewModel
{
    private Task<(string? PersonaId, string? PersonaName)>? _you;

    private bool IsYou(ServerPlayer p) => IsYou(p.Name, p.PersonaId);

    private bool IsYou(string playerName, string? personaId)
    {
        _you ??= LoadYouAsync();
        if (!_you.IsCompletedSuccessfully) return false;
        var (id, name) = _you.Result;
        return (id is { Length: > 0 } && personaId == id)
               || (name is { Length: > 0 } && string.Equals(playerName, name, StringComparison.OrdinalIgnoreCase));
    }

    private Task<(HashSet<string> Ids, HashSet<string> Names)>? _otherAccounts;

    private bool IsYourOtherAccount(ServerPlayer p)
    {
        _otherAccounts ??= LoadOtherAccountsAsync();
        if (!_otherAccounts.IsCompletedSuccessfully) return false;
        var (ids, names) = _otherAccounts.Result;
        return (p.PersonaId is { Length: > 0 } id && ids.Contains(id)) || names.Contains(p.Name);
    }

    private async Task<(HashSet<string>, HashSet<string>)> LoadOtherAccountsAsync()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var summary in await _session.Store.ListAsync(CancellationToken.None))
        {
            if (summary.IsActive) continue;
            try
            {
                if (await _session.Store.LoadAsync(summary.Id, CancellationToken.None) is not { } account) continue;
                if (account.PersonaId is { Length: > 0 } id) ids.Add(id);
                if (account.DisplayName is { Length: > 0 } name) names.Add(name);
            }
            catch (IOException) { }
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { OnPropertyChanged(nameof(Teams)); OnPropertyChanged(nameof(UnteamedPlayers)); });
        return (ids, names);
    }

    public void AccountChanged()
    {
        _you = null;
        _otherAccounts = null;
        OnPropertyChanged(nameof(Teams));
        OnPropertyChanged(nameof(UnteamedPlayers));
        MarkCurrent();
    }

    private async Task<(string?, string?)> LoadYouAsync()
    {
        try
        {
            var token = await _session.GetAccessTokenAsync();
            if (token is null) return (null, null);
            var you = await Snow.Core.Battlelog.BattlelogSession.GetPersonaAsync(token, CancellationToken.None);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { OnPropertyChanged(nameof(Teams)); OnPropertyChanged(nameof(UnteamedPlayers)); MarkCurrent(); });
            return you;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) { return (null, null); }
    }
    public bool HasUnteamedPlayers => UnteamedPlayers.Count > 0;

    public string UnteamedTitle => TeamsUnknown ? "Players"
        : UnteamedPlayers.Count > 0 && UnteamedPlayers.All(p => p.State == PlayerState.Spectating) ? "Spectators" : "Not on a team";
    public string UnteamedNote => string.Join(" · ", new[] { TeamsUnknown ? "Teams and scores aren't known for this server" : "", StateCounts(UnteamedPlayers.Select(p => p.State)) }
        .Where(part => part.Length > 0));
    private bool TeamsUnknown => UnteamedPlayers.Any(p => p.State == PlayerState.TeamUnknown);

    internal static string StateCounts(IEnumerable<PlayerState> states) => string.Join(" · ", states.GroupBy(s => s).OrderBy(g => g.Key)
        .Where(g => PlayerRow.StateLabel(g.Key).Length > 0).Select(g => CountOf(g.Key, g.Count())));

    private static string CountOf(PlayerState state, int count) => (state, count) switch
    {
        (PlayerState.Reserved, not 1) => $"{count} slots reserved",
        (PlayerState.Commander, not 1) => $"{count} commanders",
        _ => $"{count} {PlayerRow.StateLabel(state).ToLowerInvariant()}",
    };
}
