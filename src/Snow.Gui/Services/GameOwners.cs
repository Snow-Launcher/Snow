using Snow.Core.Auth;
using Snow.Core.Game;

namespace Snow.Gui.Services;

public sealed record GameOwner(string AccountId, string Name);

public sealed class GameOwners(AccountStore accounts, GuiReporter reporter, AppUi ui)
{
    private int _starting;

    public bool Starting => Volatile.Read(ref _starting) > 0;

    public IDisposable HoldWhileStarting()
    {
        Interlocked.Increment(ref _starting);
        return new Release(() => Interlocked.Decrement(ref _starting));
    }

    private sealed class Release(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    private Dictionary<string, IReadOnlyList<GameOwner>> _byGame = new(StringComparer.OrdinalIgnoreCase);

    public Func<string, Task<bool>>? Switch { get; set; }

    public Func<bool>? DownloadsActive { get; set; }

    public void Set(IEnumerable<(IEnumerable<string> Keys, IReadOnlyList<GameOwner> Owners)> games)
    {
        var map = new Dictionary<string, IReadOnlyList<GameOwner>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (keys, owners) in games)
            foreach (var key in keys.Where(k => !string.IsNullOrEmpty(k)))
                map[key] = owners;
        _byGame = map;
    }

    public IReadOnlyList<GameOwner> OwnersOf(string? key) =>
        key is not null && _byGame.TryGetValue(key, out var owners) ? owners : [];

    public async Task<bool> EnsureAsync(GameProfile? profile, string? alias = null)
    {
        var key = alias == "vu" ? "bf3" : profile?.Id ?? alias;
        var owners = OwnersOf(key);
        if (owners.Count == 0 && profile?.GameSlug is { } slug) owners = OwnersOf(slug);
        if (owners.Count == 0) return true;
        var active = accounts.GetActiveId();
        if (owners.Any(o => o.AccountId == active)) return true;
        if (Switch is not { } switchTo) return true;

        var name = profile is null ? "This game" : LibraryName(profile.DisplayName);
        if (DownloadsActive?.Invoke() == true)
        {
            reporter.Warn($"{name} is on your account {owners[0].Name}. Let your downloads finish or pause them, then try again: they'd carry on with that account.");
            return false;
        }
        var activeName = await ActiveNameAsync().ConfigureAwait(true);
        var choices = owners.Select(o => new DialogChoice($"Switch to {o.Name}", Primary: owners.Count == 1)).Prepend(new DialogChoice("Cancel")).ToArray();
        var text = owners.Count == 1
            ? $"{name} isn't on {activeName}, but on your account {owners[0].Name}. Switch to it and go on?"
            : $"{name} isn't on {activeName}, but on several of your accounts. Which one should it use?";
        var picked = await ui.AskAsync($"Switch to {(owners.Count == 1 ? owners[0].Name : "another account")}?", text, choices).ConfigureAwait(true);
        var owner = owners.FirstOrDefault(o => picked == $"Switch to {o.Name}");
        if (owner is null) return false;
        return await switchTo(owner.AccountId).ConfigureAwait(true);
    }

    private async Task<string> ActiveNameAsync()
    {
        try
        {
            return (await accounts.GetActiveAsync(CancellationToken.None).ConfigureAwait(true))?.DisplayName ?? "this account";
        }
        catch (IOException)
        {
            return "this account";
        }
    }

    private static string LibraryName(string name) => ViewModels.LibraryViewModel.CleanName(name);
}
