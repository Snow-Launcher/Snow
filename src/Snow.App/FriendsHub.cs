using System.Collections.Concurrent;
using Snow.Content.Library;
using Snow.Content.Social;
using Snow.Content.Social.Presence;

namespace Snow.App;

public sealed class PresenceBook
{
    private readonly ConcurrentDictionary<string, FriendPresence> _byPd = new();

    public event Action<FriendPresence>? Changed;

    public IReadOnlyDictionary<string, FriendPresence> All => _byPd;

    public FriendPresence? Get(string pd) => _byPd.TryGetValue(pd, out var p) ? p : null;

    public bool Update(FriendPresence presence)
    {
        var kept = _byPd.AddOrUpdate(presence.Pd, presence, (_, old) => FromClient(old) && !FromClient(presence) ? old : presence);
        if (!ReferenceEquals(kept, presence)) return false;
        Changed?.Invoke(presence);
        return true;
    }

    private static bool FromClient(FriendPresence p) => p.ClientType is "Client" or "LegacyClient";

    public static string Describe(FriendPresence? p)
    {
        var basic = p?.Basic switch
        {
            BasicPresence.Online => "online",
            BasicPresence.Away => "away",
            BasicPresence.DoNotDisturb => "busy",
            _ => "offline",
        };
        if (p is null || basic == "offline" || string.IsNullOrEmpty(p.Game)) return basic;
        return basic == "online" ? p.Game : $"{basic} · {p.Game}";
    }

    public static bool IsOnline(FriendPresence? p) => Describe(p) != "offline";
}

public sealed record FriendStatus(EaPlayer Player, FriendPresence? Presence)
{
    public string Status => PresenceBook.Describe(Presence);
    public bool Online => PresenceBook.IsOnline(Presence);
}

public sealed record FriendActionResult(bool Ok, EaPlayer? Player, string Message, IReadOnlyList<EaPlayer> Candidates);

public enum RequestAnswer { Accept, Decline, Cancel }

public sealed class FriendsHub
{
    private readonly SnowSession _session;

    private readonly ISettingsStore _settings;

    public FriendsHub(SnowSession session, ISettingsStore settings) => (_session, _settings) = (session, settings);

    public async Task<FriendsOverview> GetAsync(CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await new FriendsService(sal).GetAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EaPlayer?> GetMeAsync(CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await new FriendsService(sal).GetMeAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EaPlayer?> GetAccountPlayerAsync(string accountId, CancellationToken cancellationToken = default)
    {
        using var sal = await _session.CreateSalForAsync(accountId, cancellationToken).ConfigureAwait(false);
        return sal is null ? null : await new FriendsService(sal).GetMeAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<EaPlayer>> SearchAsync(string text, int max = 20, bool exactToo = true, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        var found = await friends.SearchAsync(text, max, cancellationToken).ConfigureAwait(false);
        if (found.Count > 0 || !exactToo) return found;
        return await FindByEaIdAsync(friends, text, cancellationToken).ConfigureAwait(false) is { } exact ? [exact] : found;
    }

    private async Task<EaPlayer?> FindByEaIdAsync(FriendsService friends, string eaId, CancellationToken cancellationToken)
    {
        if (eaId.Length is < 2 or > 32 || await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is not { } token) return null;
        if (await EaIdentity.FindByEaIdAsync(token, eaId, cancellationToken).ConfigureAwait(false) is not { } identity) return null;
        return await friends.GetPlayerAsync(identity.Pd, cancellationToken).ConfigureAwait(false)
               ?? new EaPlayer(identity.Pd, null, identity.DisplayName, null, null, null, null);
    }

    public async Task<PlayerProfile?> GetProfileAsync(string pd, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await new PlayerProfileService(sal).GetAsync(pd, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EaPlayer?> FindPlayerAsync(string nameOrPd, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        if (nameOrPd.Length > 0 && nameOrPd.All(char.IsAsciiDigit) && await friends.GetPlayerAsync(nameOrPd, cancellationToken).ConfigureAwait(false) is { } byPd) return byPd;
        if (await friends.GetMeAsync(cancellationToken).ConfigureAwait(false) is { } me && Matches(me, nameOrPd)) return me;
        var found = await friends.SearchAsync(nameOrPd, 20, cancellationToken).ConfigureAwait(false);
        return found.FirstOrDefault(p => Matches(p, nameOrPd)) ?? await FindByEaIdAsync(friends, nameOrPd, cancellationToken).ConfigureAwait(false);
    }

    public static bool Matches(EaPlayer player, string query) =>
        player.Pd == query || string.Equals(player.DisplayName, query, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(player.UniqueName, query, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(player.Nickname, query, StringComparison.OrdinalIgnoreCase);

    public async Task<FriendActionResult> SendRequestAsync(string target, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        EaPlayer player;
        if (target.All(char.IsAsciiDigit)) player = new EaPlayer(target, null, target, null, null, null, null);
        else
        {
            var found = await friends.SearchAsync(target, 20, cancellationToken).ConfigureAwait(false);
            var exact = found.Where(p => Matches(p, target)).ToList();
            if (exact.Count > 1)
                return new FriendActionResult(false, null, $"Several players are named '{target}'.", exact);
            if (exact.Count == 0)
            {
                EaPlayer? byId;
                try { byId = await FindByEaIdAsync(friends, target, cancellationToken).ConfigureAwait(false); }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    return new FriendActionResult(false, null, ex.Message, found);
                }
                if (byId is not null) player = byId;
                else if (await KnownWithoutSearchAsync(friends, target, cancellationToken).ConfigureAwait(false) is { } known) return known;
                else return new FriendActionResult(false, null, $"No EA player has the EA ID '{target}'.", found);
            }
            else player = exact[0];
        }
        if (player.Relationship is "FRIEND")
            return new FriendActionResult(true, player, $"{player.DisplayName} is already your friend.", Array.Empty<EaPlayer>());
        if (player.Relationship is "REQUEST_SENT")
            return new FriendActionResult(true, player, $"You already sent {player.DisplayName} a friend request; it's waiting for them.", Array.Empty<EaPlayer>());
        var sent = await friends.SendRequestAsync(player.Pd, cancellationToken).ConfigureAwait(false);
        return new FriendActionResult(sent, player,
            sent ? $"Friend request sent to {player.DisplayName}." : $"EA didn't send the request to {player.DisplayName}.", Array.Empty<EaPlayer>());
    }

    private static async Task<FriendActionResult?> KnownWithoutSearchAsync(FriendsService friends, string target, CancellationToken cancellationToken)
    {
        var overview = await friends.GetAsync(cancellationToken).ConfigureAwait(false);
        if (overview.Friends.FirstOrDefault(f => Matches(f, target)) is { } friend)
            return new FriendActionResult(true, friend, $"{friend.DisplayName} is already your friend.", Array.Empty<EaPlayer>());
        if (overview.Outgoing.FirstOrDefault(r => Matches(r.Player, target)) is { } sent)
            return new FriendActionResult(true, sent.Player, $"You already sent {sent.Player.DisplayName} a friend request; it's waiting for them.", Array.Empty<EaPlayer>());
        if (overview.Incoming.FirstOrDefault(r => Matches(r.Player, target)) is { } waiting)
            return new FriendActionResult(false, waiting.Player, $"{waiting.Player.DisplayName} already sent you a friend request: accept it in your friends.", Array.Empty<EaPlayer>());
        return null;
    }

    public async Task<FriendActionResult> BlockAsync(string target, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        EaPlayer? player;
        if (target.All(char.IsAsciiDigit)) player = await friends.GetPlayerAsync(target, cancellationToken).ConfigureAwait(false);
        else
        {
            var found = await friends.SearchAsync(target, 20, cancellationToken).ConfigureAwait(false);
            player = found.FirstOrDefault(p => Matches(p, target));
            if (player is null)
            {
                try { player = await FindByEaIdAsync(friends, target, cancellationToken).ConfigureAwait(false); }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    return new FriendActionResult(false, null, ex.Message, Array.Empty<EaPlayer>());
                }
            }
        }
        if (player is null) return new FriendActionResult(false, null, $"No EA player has the EA ID '{target}'.", Array.Empty<EaPlayer>());
        return await BlockAsync(friends, player, cancellationToken).ConfigureAwait(false);
    }

    public async Task<FriendActionResult> BlockAsync(EaPlayer player, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await BlockAsync(new FriendsService(sal), player, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<FriendActionResult> BlockAsync(FriendsService friends, EaPlayer player, CancellationToken cancellationToken)
    {
        var all = await friends.GetAsync(cancellationToken).ConfigureAwait(false);
        if (all.MyPd == player.Pd) return new FriendActionResult(false, player, "That's you.", Array.Empty<EaPlayer>());
        if (all.Blocked.Any(b => b.Pd == player.Pd))
            return new FriendActionResult(true, player, $"{player.DisplayName} is already blocked.", Array.Empty<EaPlayer>());
        var ok = await friends.BlockAsync(player.Pd, cancellationToken).ConfigureAwait(false);
        return new FriendActionResult(ok, player, ok ? $"Blocked {player.DisplayName}." : $"EA didn't block {player.DisplayName}.", Array.Empty<EaPlayer>());
    }

    public async Task<FriendActionResult> UnblockAsync(string target, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        var all = await friends.GetAsync(cancellationToken).ConfigureAwait(false);
        var player = all.Blocked.FirstOrDefault(p => Matches(p, target));
        if (player is null) return new FriendActionResult(false, null, $"You haven't blocked '{target}'.", all.Blocked);
        var ok = await friends.UnblockAsync(player.Pd, cancellationToken).ConfigureAwait(false);
        return new FriendActionResult(ok, player, ok ? $"Unblocked {player.DisplayName}." : $"EA didn't unblock {player.DisplayName}.", Array.Empty<EaPlayer>());
    }

    public async Task<FriendActionResult> RemoveAsync(EaPlayer friend, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var removed = await new FriendsService(sal).RemoveAsync(friend.Pd, cancellationToken).ConfigureAwait(false);
        return new FriendActionResult(removed, friend,
            removed ? $"{friend.DisplayName} is no longer your friend." : $"EA didn't remove {friend.DisplayName}.", Array.Empty<EaPlayer>());
    }

    public async Task<FriendActionResult> AnswerAsync(RequestAnswer answer, string target, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        var friends = new FriendsService(sal);
        var all = await friends.GetAsync(cancellationToken).ConfigureAwait(false);
        var pending = (answer == RequestAnswer.Cancel ? all.Outgoing : all.Incoming).Select(r => r.Player).ToList();
        var player = pending.FirstOrDefault(p => Matches(p, target));
        if (player is null)
            return new FriendActionResult(false, null, answer == RequestAnswer.Cancel
                ? $"You have no request out to '{target}'."
                : $"'{target}' hasn't sent you a friend request.", pending);

        var ok = answer switch
        {
            RequestAnswer.Accept => await friends.AcceptAsync(player.Pd, cancellationToken).ConfigureAwait(false),
            RequestAnswer.Decline => await friends.DeclineAsync(player.Pd, cancellationToken).ConfigureAwait(false),
            _ => await friends.CancelAsync(player.Pd, cancellationToken).ConfigureAwait(false),
        };
        var done = answer switch
        {
            RequestAnswer.Accept => "You're now friends with",
            RequestAnswer.Decline => "Declined the request from",
            _ => "Withdrew your request to",
        };
        return new FriendActionResult(ok, player, ok ? $"{done} {player.DisplayName}." : $"EA didn't accept that change for {player.DisplayName}.",
            Array.Empty<EaPlayer>());
    }

    public async Task<PresenceSession> OpenPresenceAsync(bool includeMe = false, string? status = null, CancellationToken cancellationToken = default)
    {
        var overview = await GetAsync(cancellationToken).ConfigureAwait(false);
        if (await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is null) throw new NotSignedInException();
        var people = overview.Friends.ToDictionary(f => f.Pd);
        var me = includeMe ? overview.MyPd : null;
        if (me is not null) people[me] = new EaPlayer(me, null, "(you)", null, null, null, null);

        var session = new PresenceSession(people, _session.GetAccessTokenAsync, () => _settings.Load().Language);
        try
        {
            await session.ConnectAsync(status, me, cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}

public sealed class PresenceSession : IAsyncDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5), SettleAtMost = TimeSpan.FromSeconds(8);
    private readonly PresenceClient _client;
    private readonly CancellationTokenSource _lost = new();

    internal PresenceSession(IReadOnlyDictionary<string, EaPlayer> people, Func<CancellationToken, Task<string?>> accessToken, Func<string?> language)
    {
        People = people;
        _client = new PresenceClient(accessToken, language: language);
        _client.PresenceReceived += p => { if (People.ContainsKey(p.Pd)) Book.Update(p); };
        _client.Disconnected += reason => { LostReason = reason; _lost.Cancel(); };
    }

    public IReadOnlyDictionary<string, EaPlayer> People { get; }

    public PresenceBook Book { get; } = new();

    public CancellationToken Lost => _lost.Token;

    public string? LostReason { get; private set; }

    public IReadOnlyList<FriendStatus> Statuses => People.Values.Select(p => new FriendStatus(p, Book.Get(p.Pd))).ToList();

    internal async Task ConnectAsync(string? status, string? me, CancellationToken cancellationToken)
    {
        var presence = status is null ? new OwnPresence(BasicPresence.Invisible) : new OwnPresence(BasicPresence.Online, status);
        await _client.ConnectAsync(presence, cancellationToken).ConfigureAwait(false);
        await _client.SubscribeToFriendsAsync(cancellationToken).ConfigureAwait(false);
        if (me is not null) await _client.SubscribeToPlayerAsync(me, cancellationToken).ConfigureAwait(false);
        var started = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - started < SettleAtMost && DateTimeOffset.UtcNow - Latest(started) < Settle)
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        foreach (var pd in People.Keys.Where(pd => Book.Get(pd) is null))
            Book.Update(new FriendPresence(pd, BasicPresence.Offline, null, null, 0, "Client", now));
    }

    private DateTimeOffset Latest(DateTimeOffset started) => _client.LastReceived > started ? _client.LastReceived : started;

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync().ConfigureAwait(false);
        _lost.Dispose();
    }
}
