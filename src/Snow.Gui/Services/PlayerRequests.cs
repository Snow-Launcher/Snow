using Snow.App;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class PlayerRequests(FriendsHub friends, GuiReporter reporter, ServerListCache cache, AvatarStore avatars, ServerBrowser browser, AppNavigation navigation)
{
    private readonly Dictionary<string, AvatarView> _avatars = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public void OpenChat(string pd, string name, AvatarView? avatar = null) => navigation.ShowChat(pd, name, avatar);

    public async Task OpenChatAsync(string name, AvatarView? avatar)
    {
        try
        {
            if (await Task.Run(() => friends.FindPlayerAsync(name)) is { } player) OpenChat(player.Pd, player.DisplayName, avatar);
            else reporter.Warn($"Couldn't find {name} on EA, so you can't message them.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            reporter.Warn($"Couldn't open a chat with {name}: {ex.Message}");
        }
    }

    public void OpenPlayer(string name, string? pd = null) => navigation.ShowPlayer(pd, name);

    public bool IsFriend(string name) => cache.FriendNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    public bool IsPending(string name, string? accountName = null) =>
        cache.PendingNames.Contains(name) || (accountName is { } a && cache.PendingNames.Contains(a));

    public string PendingName(string name, string? accountName = null) =>
        accountName is { } a && cache.PendingNames.Contains(a) ? a : name;

    public async Task AddFriendAsync(string name)
    {
        try
        {
            var result = await Task.Run(() => friends.SendRequestAsync(name));
            if (result.Ok) reporter.Info(result.Message); else reporter.Warn(result.Message);
            if (result.Ok && result.Player is { Relationship: not "FRIEND" } player)
            {
                cache.PendingNames.Add(name);
                cache.PendingNames.Add(player.DisplayName);
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            reporter.Warn($"Couldn't send {name} a friend request: {ex.Message}");
        }
    }

    public async Task WithdrawAsync(string name)
    {
        try
        {
            var result = await Task.Run(() => friends.AnswerAsync(RequestAnswer.Cancel, name));
            if (result.Ok) reporter.Info(result.Message); else reporter.Warn(result.Message);
            if (!result.Ok) return;
            cache.PendingNames.Remove(name);
            if (result.Player is { } player) cache.PendingNames.Remove(player.DisplayName);
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            reporter.Warn($"Couldn't withdraw the request to {name}: {ex.Message}");
        }
    }

    public AvatarView AvatarFor(string game, string name, string? accountName, string? gravatarMd5, Func<Task<string?>>? findGravatar = null)
    {
        var key = $"{game}:{name}";
        if (_avatars.TryGetValue(key, out var known)) return known;
        var eaName = accountName ?? name;
        findGravatar ??= ServerBrowser.HasBattlelogPage(game) ? () => browser.PlayerGravatarAsync(game, name) : null;
        var view = new AvatarView(avatars, "player2-" + key, name, null, gravatarMd5, findGravatar, () => EaPictureAsync(eaName));
        _avatars[key] = view;
        return view;
    }

    private async Task<string?> EaPictureAsync(string eaName)
    {
        try
        {
            var found = await Task.Run(() => friends.SearchAsync(eaName, 5));
            return found.FirstOrDefault(f => string.Equals(f.DisplayName, eaName, StringComparison.OrdinalIgnoreCase))?.AvatarUrl;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException) { return null; }
    }
}
