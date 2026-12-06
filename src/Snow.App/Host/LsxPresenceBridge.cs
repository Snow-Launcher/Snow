using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Core.Platform;
using Snow.LocalServer.Battlelog;
using Snow.LocalServer.Lsx;

namespace Snow.App;

internal sealed class LsxPresenceBridge(PlayState play, FriendRoster friends, FriendsHub friendsHub, AvatarCache avatars,
    IWineEnvironment wine, Func<BattlelogGameState?> gameState, IReporter reporter, bool verbose, CancellationToken stop)
{
    public LsxAccount Attach(LsxAccount account) => account with
    {
        OnSetPresence = OnGamePresence,
        OnGameConnected = _ => gameState()?.ReportGameConnected(),
        OnGameDisconnected = _ => gameState()?.ReportGameDisconnected(),
        GetOwnPresence = OwnPresence,
        GetFriendsAsync = FriendsAsync,
        GetImagePathAsync = ImagePathAsync,
    };

    private void OnGamePresence(LsxPresence presence)
    {
        gameState()?.ReportGamePresence(presence.RichPresence);
        if (play.ReportGamePresence(presence) && verbose) reporter.Info($"Game presence: {presence.RichPresence} ({presence.Presence})");
    }

    private LsxPresence OwnPresence()
    {
        if (play.Game is not { } game) return new LsxPresence("ONLINE");
        var reported = play.GamePresence;
        var name = PresenceConnection.StatusName(game);
        return new LsxPresence("INGAME", reported?.RichPresence ?? name, reported?.GamePresence, reported?.SessionId, name, game.OfferId);
    }

    private async Task<IReadOnlyList<LsxFriend>> FriendsAsync()
    {
        var list = friends.List;
        if (list is null)
        {
            try { friends.List = list = (await friendsHub.GetAsync(stop).ConfigureAwait(false)).Friends; }
            catch (Exception) when (!stop.IsCancellationRequested) { return Array.Empty<LsxFriend>(); }
        }
        _ = WarmAvatarsAsync(list.Select(f => f.Pd).ToList());
        return list.OrderBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(f => new LsxFriend(f.Pd, f.PersonaId ?? f.Pd, f.DisplayName, ToLsx(friends.Presence.Get(f.Pd)))).ToList();
    }

    private static readonly int[] GameAvatarSizes = [208, 416];

    private Task WarmAvatarsAsync(IReadOnlyList<string> pds) =>
        Parallel.ForEachAsync(pds.SelectMany(pd => GameAvatarSizes.Select(size => (pd, size))),
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = stop },
            async (item, ct) =>
            {
                try { await avatars.GetAsync(item.pd, item.size, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { }
            });

    private async Task<string?> ImagePathAsync(string imageId, int width, int height)
    {
        if (!imageId.StartsWith("user:", StringComparison.Ordinal))
            return imageId.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || imageId.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? imageId : null;
        var file = await avatars.GetAsync(imageId["user:".Length..], Math.Max(width, height), stop).ConfigureAwait(false);
        if (file is null) return null;
        try
        {
            var folder = Path.Combine(OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : wine.LocalAppData(), "Origin", "AvatarsCache");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Path.GetFileName(file));
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(file).Length) File.Copy(file, target, overwrite: true);
            return OperatingSystem.IsWindows() ? target : wine.ToWindowsPath(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (verbose) reporter.Warn($"Avatar for the game not placed: {ex.Message}");
            return null;
        }
    }

    internal static LsxPresence ToLsx(FriendPresence? p)
    {
        var state = p?.Basic switch
        {
            BasicPresence.Online when p.InGame => "INGAME",
            BasicPresence.Online => "ONLINE",
            BasicPresence.DoNotDisturb => "BUSY",
            BasicPresence.Away => "IDLE",
            _ => "OFFLINE",
        };
        return new LsxPresence(state, p?.Game, p?.Game);
    }
}
