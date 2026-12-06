using System.Globalization;

namespace Snow.Content.Social.Presence;

internal sealed record PresenceSessionCreated(string SessionId, byte[] Token);

internal sealed record PresenceSessionState(
    string Id, bool Online, DateTimeOffset Updated, string? Platform, IReadOnlyDictionary<string, object> Properties,
    string? Network = null, string? ClientId = null, string? Title = null, string? Detail = null);

internal sealed record PresenceNotice(string Pd, bool PlayerOnline, PresenceSessionState? Session);

internal static class PresenceMessages
{
    public const string Availability = "ea_app.presenceAvailability", Invisible = "ea_app.presenceIsInvisible",
        GameTitle = "ea_app.gameTitle", ProductId = "ea_app.productId", RichPresence = "ea_app.richPresence", SnowPlayKey = "snow.play";

    public const int AvailabilityOnline = 1, AvailabilityAway = 3;

    private static readonly long MinUnixSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    public static byte[] CreateSession(string? locale) => new ProtoWriter()
        .Message(1, info => info
            .Message(1, id => id.String(1, "EA"))
            .Message(3, id => id.String(1, "PC"))
            .String(4, locale))
        .ToArray();

    public static PresenceSessionCreated ReadCreated(ReadOnlyMemory<byte> response)
    {
        string? id = null;
        byte[]? token = null;
        foreach (var f in ProtoReader.Fields(response))
        {
            if (f.Number == 1) id = f.AsString();
            else if (f.Number == 2) token = f.Payload.ToArray();
        }
        if (string.IsNullOrEmpty(id) || token is null) throw new PresenceException("EA's presence service didn't open a session.");
        return new PresenceSessionCreated(id, token);
    }

    public static byte[] WithToken(byte[] token) => new ProtoWriter().Message(1, token).ToArray();

    public static byte[] WithPresence(byte[] token, OwnPresence presence) =>
        new ProtoWriter().Message(1, token).Message(2, Update(presence)).ToArray();

    public static byte[] SubscribePlayer(byte[] token, string pd) =>
        new ProtoWriter().Message(1, token).Message(2, id => id.String(1, pd)).ToArray();

    public static byte[] Update(OwnPresence presence)
    {
        var invisible = presence.Basic is BasicPresence.Invisible or BasicPresence.Offline;
        var w = new ProtoWriter().Bool(1, invisible);
        void Property(string key, Action<ProtoWriter> value) => w.Message(2, entry => entry.String(1, key).Message(2, value));
        Property(Invisible, v => v.Integer(3, invisible ? 1 : 0));
        Property(Availability, v => v.Integer(3, presence.Basic == BasicPresence.Away ? AvailabilityAway : AvailabilityOnline));
        if (!invisible)
        {
            if (!string.IsNullOrEmpty(presence.GameTitle)) Property(GameTitle, v => v.String(1, presence.GameTitle));
            if (!string.IsNullOrEmpty(presence.OfferId)) Property(ProductId, v => v.String(1, presence.OfferId));
            if (!string.IsNullOrEmpty(presence.RichPresence)) Property(RichPresence, v => v.String(1, presence.RichPresence));
            if (presence.Snow is not null) Property(SnowPlayKey, v => v.String(1, SnowPlayData.Write(presence.OfferId, presence.Snow)));
        }
        return w.ToArray();
    }

    public static PresenceNotice? ReadNotice(ReadOnlyMemory<byte> response)
    {
        foreach (var f in ProtoReader.Fields(response))
            if (f.Number == 1) return ReadNotification(f.Payload);
        return null;
    }

    private static PresenceNotice? ReadNotification(ReadOnlyMemory<byte> body)
    {
        string? pd = null;
        var online = false;
        PresenceSessionState? session = null;
        foreach (var f in ProtoReader.Fields(body))
        {
            switch (f.Number)
            {
                case 1 or 5: pd = Id(f.Payload); break;
                case 2: online = f.Varint != 0; break;
                case 4: session = ReadSession(f.Payload); break;
            }
        }
        return string.IsNullOrEmpty(pd) ? null : new PresenceNotice(pd, online, session);
    }

    private static PresenceSessionState? ReadSession(ReadOnlyMemory<byte> body)
    {
        string? id = null, platform = null, network = null, clientId = null, title = null, detail = null;
        var online = false;
        var updated = DateTimeOffset.MinValue;
        var properties = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var f in ProtoReader.Fields(body))
        {
            switch (f.Number)
            {
                case 1: id = f.AsString(); break;
                case 2: online = f.Varint != 0; break;
                case 3: updated = Timestamp(f.Payload); break;
                case 4:
                    foreach (var c in ProtoReader.Fields(f.Payload))
                    {
                        if (c.Number == 1) network = Id(c.Payload);
                        else if (c.Number == 2) clientId = Id(c.Payload);
                        else if (c.Number == 3) platform = Id(c.Payload);
                    }
                    break;
                case 5: title = f.AsString(); break;
                case 6: detail = f.AsString(); break;
                case 7:
                    string? key = null;
                    object? value = null;
                    foreach (var e in ProtoReader.Fields(f.Payload))
                    {
                        if (e.Number == 1) key = e.AsString();
                        else if (e.Number == 2) value = Value(e.Payload);
                    }
                    if (!string.IsNullOrEmpty(key) && value is not null) properties[key] = value;
                    break;
            }
        }
        return string.IsNullOrEmpty(id) ? null
            : new PresenceSessionState(id, online, updated, platform, properties, network, clientId, NullIfEmpty(title), NullIfEmpty(detail));
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static object Value(ReadOnlyMemory<byte> body)
    {
        foreach (var f in ProtoReader.Fields(body))
        {
            if (f.Number == 1) return f.AsString();
            if (f.Number == 3) return (long)f.Varint;
        }
        return 0L;
    }

    private static string? Id(ReadOnlyMemory<byte> body)
    {
        foreach (var f in ProtoReader.Fields(body))
            if (f.Number == 1) return f.AsString();
        return null;
    }

    private static DateTimeOffset Timestamp(ReadOnlyMemory<byte> body)
    {
        long seconds = 0, nanos = 0;
        foreach (var f in ProtoReader.Fields(body))
        {
            if (f.Number == 1) seconds = (long)f.Varint;
            else if (f.Number == 2) nanos = (long)f.Varint;
        }
        if (seconds < MinUnixSeconds || seconds >= MaxUnixSeconds) return DateTimeOffset.MinValue;
        return DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(Math.Clamp(nanos, 0, 999_999_999) / 100);
    }

    public static byte[] GetProduct(string clientId, string? locale) => new ProtoWriter()
        .Message(1, id => id.String(1, clientId))
        .String(2, locale)
        .ToArray();

    public static string? ReadProductName(ReadOnlyMemory<byte> response)
    {
        foreach (var f in ProtoReader.Fields(response))
        {
            if (f.Number != 1) continue;
            foreach (var r in ProtoReader.Fields(f.Payload))
                if (r.Number == 1 && r.AsString() is { Length: > 0 } name) return name;
        }
        return null;
    }

    public static string? Locale(string? chosen = null) =>
        chosen is { Length: > 0 } ? chosen.Replace('_', '-')
        : CultureInfo.CurrentUICulture.Name is { Length: > 0 } name ? name : null;
}

internal sealed class PresenceTracker
{
    private const int PlatformPc = 3;
    private readonly Dictionary<string, Dictionary<string, PresenceSessionState>> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public FriendPresence Apply(PresenceNotice notice, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue(notice.Pd, out var sessions)) _sessions[notice.Pd] = sessions = new(StringComparer.Ordinal);
            if (notice.Session is { } session)
            {
                if (session.Online) sessions[session.Id] = session;
                else sessions.Remove(session.Id);
            }
            if (!notice.PlayerOnline) sessions.Clear();
            return Describe(notice.Pd, sessions.Values, now);
        }
    }

    public static FriendPresence Describe(string pd, IEnumerable<PresenceSessionState> sessions, DateTimeOffset now, GameClientNames? names = null)
    {
        names ??= GameClientNames.Shared;
        var best = sessions
            .Where(s => !Flag(s, PresenceMessages.Invisible))
            .OrderByDescending(s => Text(s, PresenceMessages.GameTitle) is not null || Text(s, PresenceMessages.ProductId) is not null || IsGame(s, names))
            .ThenByDescending(s => Number(s, PresenceMessages.Availability) != PresenceMessages.AvailabilityAway)
            .ThenByDescending(s => s.Updated)
            .FirstOrDefault();
        if (best is null) return new FriendPresence(pd, BasicPresence.Offline, null, null, 0, "Client", now);

        var basic = Number(best, PresenceMessages.Availability) == PresenceMessages.AvailabilityAway ? BasicPresence.Away : BasicPresence.Online;
        var title = Text(best, PresenceMessages.GameTitle);
        var rich = Text(best, PresenceMessages.RichPresence);
        var game = title is null ? null : rich is null ? title : $"{title}: {rich}";
        var name = title;
        if (game is null && IsGame(best, names)) (name, game) = GameSession(best, names);
        var platform = string.Equals(best.Platform, "PC", StringComparison.OrdinalIgnoreCase) ? PlatformPc : 0;
        return new FriendPresence(pd, basic, game, Text(best, PresenceMessages.ProductId), platform, "Client", now,
            SnowPlayData.Read(Text(best, PresenceMessages.SnowPlayKey))) { GameName = name };
    }

    private static bool IsGame(PresenceSessionState s, GameClientNames names) =>
        !string.Equals(s.Network, "EA", StringComparison.OrdinalIgnoreCase) && (s.Title is not null || s.ClientId is not null && names.Find(s.ClientId) is not null);

    private static (string Name, string Text) GameSession(PresenceSessionState s, GameClientNames names)
    {
        var name = s.ClientId is not null && names.Find(s.ClientId) is { } known ? known : "A game";
        var where = s.Platform is { Length: > 0 } platform && !string.Equals(platform, "PC", StringComparison.OrdinalIgnoreCase) ? $" on {platform}" : "";
        return (name, s.Title is { } title ? $"{name}{where}: {title}" : name + where);
    }

    private static string? Text(PresenceSessionState s, string key) =>
        s.Properties.TryGetValue(key, out var v) && v is string text && text.Length > 0 ? text : null;

    private static long? Number(PresenceSessionState s, string key) =>
        s.Properties.TryGetValue(key, out var v) && v is long n ? n : null;

    private static bool Flag(PresenceSessionState s, string key) => Number(s, key) is > 0;
}
