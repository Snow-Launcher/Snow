using Snow.App;
using Snow.Content.Social;

namespace Snow.Gui.ViewModels;

public sealed partial class FriendsViewModel
{
    private async Task SearchAsync(bool now)
    {
        var search = ++_search;
        var text = SearchText.Trim();
        if (text != _foundFor) (_found, _foundFor) = ([], null);
        _isSearchRunning = text.Length >= ShortestSearch;
        _searchError = null;
        _searchedExactly = false;
        ShowResults();
        if (!_isSearchRunning) return;
        if (!now) await Task.Delay(SearchDelay);
        if (search != _search) return;
        try
        {
            var found = await Task.Run(() => _hub.SearchAsync(text, ResultsShown, exactToo: false));
            if (search != _search) return;
            (_found, _foundFor) = (found.OrderBy(p => FriendsHub.Matches(p, text) ? 0 : 1).ToList(), text);
            if (now && !found.Any(p => FriendsHub.Matches(p, text)))
            {
                ShowResults();
                var exact = await Task.Run(() => _hub.FindPlayerAsync(text));
                if (search != _search) return;
                if (exact is not null) _found = [exact, .. _found];
                _searchedExactly = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException or Snow.Content.Library.SalGraphQlException)
        {
            if (search != _search) return;
            _searchError = $"Couldn't search: {ex.Message}";
        }
        _isSearchRunning = false;
        ShowResults();
    }

    private void ShowResults()
    {
        var text = SearchText.Trim();
        var friends = text.Length == 0 ? [] : _overview?.Friends.Where(f => f.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase) ?? Enumerable.Empty<EaPlayer>();
        Update(Results, friends.Concat(text.Length == 0 ? [] : _found).DistinctBy(p => p.Pd).Where(p => p.Pd != _overview?.MyPd).Select(ResultOf),
            (a, b) => a.Player.Pd == b.Player.Pd && a.Relation == b.Relation);
        SearchNote = text.Length == 0 ? null
            : _searchError
              ?? (text.Length < ShortestSearch ? $"Type {ShortestSearch} letters or more to search all EA players."
                : _isSearchRunning ? "Searching ..."
                : _searchedExactly ? Results.Count == 0 ? "No players found." : null
                : Results.Any(x => FriendsHub.Matches(x.Player, text)) ? null
                : Results.Count == 0 ? "No players found. Press Enter to look for exactly this EA ID." : "Not there? Press Enter to look for exactly this EA ID.");
        foreach (var n in new[] { nameof(IsSearching), nameof(SearchNote), nameof(HasSearchNote) }) OnPropertyChanged(n);
    }

    public event Action? Rebuilt;

    public ResultRow? RelationTo(string pd, string name) => _overview is null || pd == _overview.MyPd ? null : ResultOf(Stranger(pd, name));

    private ResultRow ResultOf(EaPlayer player)
    {
        var o = _overview;
        var friend = o?.Friends.Any(f => f.Pd == player.Pd) ?? player.Relationship == "FRIEND";
        var asked = o?.Incoming.Any(r => r.Player.Pd == player.Pd) == true;
        var sent = o?.Outgoing.Any(r => r.Player.Pd == player.Pd) == true;
        var blocked = o?.Blocked.Any(b => b.Pd == player.Pd) == true;
        var relation = friend ? RowFor(player.Pd)?.Status ?? "Your friend" : asked ? "Wants to be your friend" : sent ? "Friend request sent" : blocked ? "Blocked" : "";
        return new ResultRow(player, relation, MenuOf(player), new Command(() => UiTask.Run(asked ? AnswerAsync(RequestAnswer.Accept, player) : AddAsync(player))))
        {
            Avatar = RowFor(player.Pd)?.Avatar ?? (player.AvatarUrl is null ? StrangerAvatar(player.Pd, player.DisplayName) : AvatarOf(player)),
            CanAdd = !friend && !sent && !blocked,
            AddTip = asked ? "Accept friend request" : "Add friend",
        };
    }

    private async Task AddAsync(EaPlayer player)
    {
        try
        {
            var result = await Task.Run(() => _hub.SendRequestAsync(player.Pd));
            if (result.Ok) _reporter.Info($"Friend request sent to {player.DisplayName}.");
            else _reporter.Warn($"EA didn't send the request to {player.DisplayName}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            _reporter.Warn($"Couldn't send {player.DisplayName} a friend request: {ex.Message}");
            return;
        }
        await LoadAsync();
    }
}
