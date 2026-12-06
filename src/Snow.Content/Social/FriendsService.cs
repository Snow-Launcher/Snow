using System.Text.Json;
using Snow.Content.Library;

namespace Snow.Content.Social;

public sealed record EaPlayer(
    string Pd, string? PersonaId, string DisplayName, string? UniqueName, string? Nickname,
    string? Relationship, string? AvatarUrl);

public sealed record FriendRequest(EaPlayer Player, string? Date);

public sealed record FriendsOverview(
    string? MyPd,
    IReadOnlyList<EaPlayer> Friends,
    IReadOnlyList<FriendRequest> Incoming,
    IReadOnlyList<FriendRequest> Outgoing,
    IReadOnlyList<EaPlayer> Blocked);

public sealed class FriendsService
{
    private const int PageSize = 100;

    private const string PlayerFields =
        "pd psd displayName uniqueName nickname relationship avatar { large { path } medium { path } small { path } }";

    private readonly SalGraphQlClient _sal;

    public FriendsService(SalGraphQlClient sal) => _sal = sal;

    public async Task<FriendsOverview> GetAsync(CancellationToken cancellationToken)
    {
        var friends = new List<EaPlayer>();
        var incoming = new List<FriendRequest>();
        var outgoing = new List<FriendRequest>();
        var blocked = new List<EaPlayer>();
        string? myPd = null;

        for (var offset = 0; ; offset += PageSize)
        {
            var extras = offset == 0
                ? $@"inboundFriendInvitations(paging: {{offset: 0, limit: 99}}) {{ items {{ date player {{ {PlayerFields} }} }} }}
                     outboundFriendInvitations(paging: {{offset: 0, limit: 99}}) {{ items {{ date player {{ {PlayerFields} }} }} }}
                     blockedPlayers(paging: {{offset: 0, limit: 99}}) {{ items {{ playerV2 {{ {PlayerFields} }} }} }}"
                : "";
            var data = await _sal.RawQueryAsync(
                $@"query($offset: Int!, $limit: Int!) {{ me {{ pd
                     friends(paging: {{limit: $limit, offset: $offset}}) {{ hasNextPage items {{ player {{ {PlayerFields} }} }} }}
                     {extras} }} }}",
                new { offset, limit = PageSize }, cancellationToken).ConfigureAwait(false);

            var me = data.GetProperty("me");
            myPd ??= Str(me, "pd");
            var page = me.GetProperty("friends");
            friends.AddRange(Items(page).Select(i => Player(i.GetProperty("player"))).OfType<EaPlayer>());
            if (offset == 0)
            {
                incoming.AddRange(Requests(me, "inboundFriendInvitations"));
                outgoing.AddRange(Requests(me, "outboundFriendInvitations"));
                if (me.TryGetProperty("blockedPlayers", out var b))
                    blocked.AddRange(Items(b).Select(i => Player(i.GetProperty("playerV2"))).OfType<EaPlayer>());
            }
            if (!(page.TryGetProperty("hasNextPage", out var next) && next.ValueKind == JsonValueKind.True)) break;
        }
        await FillNamesAsync(friends, cancellationToken).ConfigureAwait(false);
        return new FriendsOverview(myPd, friends, incoming, outgoing, blocked);
    }

    public async Task<EaPlayer?> GetPlayerAsync(string pd, CancellationToken cancellationToken)
    {
        var data = await _sal.RawQueryAsync($"query($pd: ID!) {{ playerByPd(pd: $pd) {{ {PlayerFields} }} }}", new { pd }, cancellationToken).ConfigureAwait(false);
        return data.TryGetProperty("playerByPd", out var p) ? Player(p) : null;
    }

    public async Task<EaPlayer?> GetMeAsync(CancellationToken cancellationToken)
    {
        var me = await _sal.RawQueryAsync("query { me { pd } }", null, cancellationToken).ConfigureAwait(false);
        if (!me.TryGetProperty("me", out var m) || Str(m, "pd") is not { Length: > 0 } pd) return null;
        var data = await _sal.RawQueryAsync($"query($pd: ID!) {{ playerByPd(pd: $pd) {{ {PlayerFields} }} }}", new { pd }, cancellationToken).ConfigureAwait(false);
        return data.TryGetProperty("playerByPd", out var p) ? Player(p) : null;
    }

    public async Task FillNamesAsync(List<EaPlayer> players, CancellationToken cancellationToken)
    {
        var nameless = players.Select((p, i) => (p, i)).Where(x => x.p.DisplayName.StartsWith("(unnamed player", StringComparison.Ordinal)).ToList();
        foreach (var chunk in nameless.Chunk(50))
        {
            var query = "query { " + string.Join(" ", chunk.Select((x, n) =>
                $"u{n}: playerByPd(pd: \"{x.p.Pd}\") {{ {PlayerFields} }}")) + " }";
            JsonElement data;
            try { data = await _sal.RawQueryAsync(query, null, cancellationToken).ConfigureAwait(false); }
            catch (SalGraphQlException) { return; }
            for (var n = 0; n < chunk.Length; n++)
                if (data.TryGetProperty($"u{n}", out var found) && Player(found) is { } better && !better.DisplayName.StartsWith("(unnamed player", StringComparison.Ordinal))
                    players[chunk[n].i] = chunk[n].p with { DisplayName = better.DisplayName, Nickname = better.Nickname ?? chunk[n].p.Nickname };
        }
    }

    public async Task<IReadOnlyList<EaPlayer>> SearchAsync(string text, int max, CancellationToken cancellationToken)
    {
        var data = await _sal.RawQueryAsync(
            $@"query($searchText: String!, $pageSize: Int!) {{
                 players(searchText: $searchText, paging: {{pageNumber: 1, pageSize: $pageSize}}) {{ items {{ {PlayerFields} }} }} }}",
            new { searchText = text, pageSize = max }, cancellationToken).ConfigureAwait(false);
        return Items(data.GetProperty("players")).Select(Player).OfType<EaPlayer>().ToList();
    }

    public Task<bool> SendRequestAsync(string pd, CancellationToken ct) => InvitationAsync("friendInvitationSend", pd, ct);

    public Task<bool> AcceptAsync(string pd, CancellationToken ct) => InvitationAsync("friendInvitationAccept", pd, ct);

    public Task<bool> DeclineAsync(string pd, CancellationToken ct) => InvitationAsync("friendInvitationReject", pd, ct);

    public Task<bool> CancelAsync(string pd, CancellationToken ct) => InvitationAsync("friendInvitationCancel", pd, ct);

    public Task<bool> RemoveAsync(string pd, CancellationToken ct) => InvitationAsync("friendRemove", pd, ct);

    public Task<bool> BlockAsync(string pd, CancellationToken ct) => InvitationAsync("playerBlockByPd", pd, ct);

    public Task<bool> UnblockAsync(string pd, CancellationToken ct) => InvitationAsync("playerUnblockByPd", pd, ct);

    private async Task<bool> InvitationAsync(string mutation, string pd, CancellationToken cancellationToken)
    {
        var data = await _sal.RawQueryAsync(
            $"mutation($pd: String!) {{ {mutation}(input: {{pd: $pd}}) {{ success }} }}",
            new { pd }, cancellationToken).ConfigureAwait(false);
        return data.TryGetProperty(mutation, out var r) && r.ValueKind == JsonValueKind.Object &&
               r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True;
    }

    private static IEnumerable<FriendRequest> Requests(JsonElement me, string field) =>
        me.TryGetProperty(field, out var list)
            ? Items(list).Select(i => Player(i.GetProperty("player")) is { } p ? new FriendRequest(p, Str(i, "date")) : null).OfType<FriendRequest>()
            : Enumerable.Empty<FriendRequest>();

    private static IEnumerable<JsonElement> Items(JsonElement parent) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    private static EaPlayer? Player(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || Str(p, "pd") is not { } pd) return null;
        string? avatar = null;
        if (p.TryGetProperty("avatar", out var a) && a.ValueKind == JsonValueKind.Object)
            foreach (var size in new[] { "large", "medium", "small" })
                if (a.TryGetProperty(size, out var img) && Str(img, "path") is { Length: > 0 } path) { avatar = path; break; }
        var nickname = Str(p, "nickname");
        return new EaPlayer(pd, Str(p, "psd"), BestName(Str(p, "displayName"), nickname, pd), Str(p, "uniqueName"), nickname,
            Str(p, "relationship"), avatar);
    }

    public static string BestName(string? displayName, string? nickname, string pd)
    {
        static bool Placeholder(string? s) =>
            string.IsNullOrWhiteSpace(s) || (s.Length == 16 && s.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'));
        if (!Placeholder(displayName)) return displayName!;
        if (!string.IsNullOrWhiteSpace(nickname)) return nickname!;
        return $"(unnamed player {pd})";
    }

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
