using System.Net;
using System.Text.Json;
using Snow.Content.Social.Presence;

namespace Snow.Content.Social.Chat;

internal readonly record struct ChatFrame(bool Social, string RequestId, int Body, ReadOnlyMemory<byte> Payload);

internal readonly record struct ChatResult(bool Ok, string? Error);

internal static class ChatMessages
{
    public const int Notification = 8, ChatInitiate = 9, ChatMembersRequest = 11, ChatMembers = 12, Error = 13, ReconnectRequest = 14, Success = 15,
        ChatChannels = 18, Heartbeat = 20, UserMembershipChange = 25, SessionNotification = 40, ChatChannelsRequestV2 = 42, ChatChannelUpdate = 43,
        LoginRequestV3 = 46;

    public const int PublishTextRequest = 4, PublishResponse = 6, ChannelMessage = 7, SubscribeRequest = 8, SubscribeResponse = 9,
        HistoryRequest = 12, HistoryResponse = 13, LogoutRequest = 14;

    private const int TypePublishText = 3, TypeSubscribe = 7, TypeHistory = 11, TypeLogout = 13;
    private const int UserTypeNucleus = 2, PlatformPc = 3, TextMessageType = 1, CrossGame = 2, RegularMessage = 1, QuickMessage = 3;
    private const int ForceDisconnect = 2, ChannelUpdated = 5, MembershipAdded = 1;
    private const string ProductId = "origin", EaAppProduct = "01eb04f5-ad3f-7a1c-ff56-892bb262b1a4";
    private const string LineBreak = "(%!)";

    public static byte[] Control(string requestId, int body, Action<ProtoWriter> build) =>
        new ProtoWriter().Message(1, v1 => v1.String(1, requestId).Message(body, build)).ToArray();

    public static byte[] Social(string requestId, int body, Action<ProtoWriter> build) =>
        new ProtoWriter().Message(1, header => header.Varint(1, TypeOf(body)).String(2, requestId)).Message(body, build).ToArray();

    private static int TypeOf(int body) => body switch
    {
        PublishTextRequest => TypePublishText,
        SubscribeRequest => TypeSubscribe,
        HistoryRequest => TypeHistory,
        LogoutRequest => TypeLogout,
        _ => throw new ArgumentOutOfRangeException(nameof(body)),
    };

    public static ChatFrame Open(ReadOnlyMemory<byte> message)
    {
        ReadOnlyMemory<byte> first = default;
        foreach (var f in ProtoReader.Fields(message))
        {
            if (f.Number == 1) first = f.Payload;
            else return new ChatFrame(true, Text(first, 2), f.Number, f.Payload);
        }
        var requestId = "";
        foreach (var f in ProtoReader.Fields(first))
        {
            if (f.Number != 1) return new ChatFrame(false, requestId, f.Number, f.Payload);
            requestId = f.AsString();
        }
        return new ChatFrame(false, requestId, 0, default);
    }

    public static Action<ProtoWriter> Login(string token, string clientVersion) => w => w
        .String(1, token)
        .Varint(4, UserTypeNucleus)
        .String(5, ProductId)
        .Varint(6, PlatformPc)
        .String(7, clientVersion);

    public static readonly Action<ProtoWriter> Empty = _ => { };

    public static Action<ProtoWriter> Channels() => w => w
        .Bool(1, true)
        .Bool(2, true)
        .Varint(3, TextMessageType)
        .Varint(5, CrossGame);

    public static Action<ProtoWriter> Channel(string channelId) => w => w.String(1, channelId);

    public static Action<ProtoWriter> Initiate(string pd) => w => w
        .Message(2, player => player.String(1, pd).String(2, ProductId))
        .Bool(3, true);

    public static Action<ProtoWriter> Read(string channelId, DateTimeOffset at) => w => w.String(1, channelId).String(2, Timestamp(at));

    public static Action<ProtoWriter> Publish(string channelId, string text) => w => w
        .String(1, channelId)
        .String(2, Encode(text))
        .Varint(3, RegularMessage)
        .Message(7, context => context
            .Message(1, network => network.String(1, "EA"))
            .Message(2, platform => platform.String(1, "PC"))
            .Message(3, product => product.String(1, EaAppProduct)));

    public static Action<ProtoWriter> History(string channelId, DateTimeOffset before, int count) => w => w
        .String(1, channelId)
        .String(2, Timestamp(before))
        .Varint(3, count)
        .String(4, "TEXT_MESSAGE");

    public static string Timestamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string Encode(string text) => text.ReplaceLineEndings(LineBreak);

    public static string Decode(string text) => WebUtility.HtmlDecode(text).Replace(LineBreak, "\n", StringComparison.Ordinal);

    public static string ReadError(ReadOnlyMemory<byte> payload)
    {
        var code = Text(payload, 1);
        var message = Text(payload, 2);
        return message.Length > 0 ? message : code.Length > 0 ? code : "EA refused it without saying why";
    }

    public static string? ReadInitiated(ReadOnlyMemory<byte> success)
    {
        var id = Text(Nested(Nested(success, 2), 1), 1);
        return id.Length > 0 ? id : null;
    }

    public static IReadOnlyList<ChatChannel> ReadChannels(ReadOnlyMemory<byte> payload) =>
        ProtoReader.Fields(payload).Where(f => f.Number == 1).Select(f => ReadChannel(f.Payload)).Where(c => c.Id.Length > 0).ToList();

    public static ChatChannel? ReadJoined(ReadOnlyMemory<byte> membershipChange) =>
        Number(membershipChange, 1) == MembershipAdded && ReadChannel(Nested(membershipChange, 2)) is { Id.Length: > 0 } channel ? channel : null;

    private static ChatChannel ReadChannel(ReadOnlyMemory<byte> payload)
    {
        string id = "";
        int type = 0, unread = 0;
        ChatMessage? last = null;
        DateTimeOffset? read = null;
        foreach (var f in ProtoReader.Fields(payload))
        {
            switch (f.Number)
            {
                case 1: id = f.AsString(); break;
                case 3: type = (int)f.Varint; break;
                case 4: unread = Math.Max(0, (int)f.Varint); break;
                case 5:
                    var sender = Text(f.Payload, 1) is { Length: > 0 } persona ? persona : Text(Nested(f.Payload, 6), 1);
                    if (sender.Length > 0) last = new ChatMessage("", sender, Text(f.Payload, 2), Decode(Text(f.Payload, 4)), Time(Text(f.Payload, 3)));
                    break;
                case 6: read = Time(f.AsString()) is var at && at > DateTimeOffset.MinValue ? at : null; break;
            }
        }
        return new ChatChannel(id, type, unread, last) { ReadUntil = read };
    }

    public static IReadOnlyList<ChatMember> ReadMembers(ReadOnlyMemory<byte> payload) =>
        ProtoReader.Fields(payload).Where(f => f.Number == 4)
            .Select(f => new ChatMember(Text(Nested(f.Payload, 1), 1), Text(f.Payload, 2)))
            .Where(m => m.Pd.Length > 0).ToList();

    public static (string ChannelId, ChatMessage Message)? ReadChannelMessage(ReadOnlyMemory<byte> payload)
    {
        string id = "", channel = "", sent = "";
        ReadOnlyMemory<byte>? text = null;
        foreach (var f in ProtoReader.Fields(payload))
        {
            switch (f.Number)
            {
                case 1: id = f.AsString(); break;
                case 2: channel = f.AsString(); break;
                case 3: sent = f.AsString(); break;
                case 5: text = f.Payload; break;
            }
        }
        if (text is not { } content || channel.Length == 0) return null;
        var from = Text(content, 1) is { Length: > 0 } persona ? persona : Text(Nested(content, 5), 1);
        if (from.Length == 0) return null;
        return (channel, new ChatMessage(id, from, Text(content, 2), ReadText(content), Time(sent)));
    }

    private static string ReadText(ReadOnlyMemory<byte> content)
    {
        var text = Decode(Text(content, 3));
        if (text.Length > 0 || Number(content, 10) != QuickMessage) return text;
        foreach (var property in ProtoReader.Fields(content).Where(f => f.Number == 13))
            if (Text(Nested(property.Payload, 2), 1) is { Length: > 0 } emoji) return emoji;
        return Text(Nested(content, 11), 1);
    }

    public static (ChatResult Result, IReadOnlyList<ChatMessage> Messages) ReadHistory(ReadOnlyMemory<byte> payload)
    {
        var messages = ProtoReader.Fields(payload).Where(f => f.Number == 3).Select(f => ReadChannelMessage(f.Payload)?.Message).OfType<ChatMessage>().ToList();
        return (Result(payload, 2, 4, 5), messages);
    }

    public static ChatResult ReadSubscribed(ReadOnlyMemory<byte> payload) => Result(payload, 2, 3, 4);

    public static (ChatResult Result, string Id, DateTimeOffset Sent) ReadPublished(ReadOnlyMemory<byte> payload) =>
        (Result(payload, 1, 2, 3), Text(payload, 4), Time(Text(payload, 5)));

    private static ChatResult Result(ReadOnlyMemory<byte> payload, int success, int code, int message)
    {
        if (Number(payload, success) == 1) return new ChatResult(true, null);
        var said = Text(payload, message) is { Length: > 0 } m ? m : Text(payload, code);
        return new ChatResult(false, said.Length > 0 ? said : null);
    }

    public static ChatInvite? ReadInvite(ReadOnlyMemory<byte> notification)
    {
        if (Text(notification, 1) != "CHAT_INVITE") return null;
        try
        {
            using var doc = JsonDocument.Parse(Text(notification, 2));
            var root = doc.RootElement;
            if (Property(root, "channel") is not { } channel || String(channel, "id") is not { Length: > 0 } id) return null;
            var members = Property(root, "members") is { ValueKind: JsonValueKind.Array } list
                ? list.EnumerateArray().Select(m => new ChatMember(String(m, "playerId") ?? "", String(m, "displayName") ?? "")).Where(m => m.Pd.Length > 0).ToList()
                : [];
            return new ChatInvite(id, Property(root, "from") is { } from ? String(from, "playerId") : null, members);
        }
        catch (JsonException) { return null; }
    }

    public static (bool ForcedOut, string? ReadChannelId, string Message) ReadSessionNotification(ReadOnlyMemory<byte> payload)
    {
        var type = Number(payload, 1);
        var channel = type == ChannelUpdated ? Text(Nested(payload, 6), 1) : "";
        return (type == ForceDisconnect, channel.Length > 0 ? channel : null, Text(payload, 2));
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    private static string? String(JsonElement element, string name) => Property(element, name) switch
    {
        { ValueKind: JsonValueKind.String } s => s.GetString(),
        { ValueKind: JsonValueKind.Number } n => n.GetRawText(),
        _ => null,
    };

    private static string Text(ReadOnlyMemory<byte> message, int field)
    {
        foreach (var f in ProtoReader.Fields(message))
            if (f.Number == field) return f.AsString();
        return "";
    }

    private static int Number(ReadOnlyMemory<byte> message, int field)
    {
        foreach (var f in ProtoReader.Fields(message))
            if (f.Number == field) return (int)f.Varint;
        return 0;
    }

    private static ReadOnlyMemory<byte> Nested(ReadOnlyMemory<byte> message, int field)
    {
        foreach (var f in ProtoReader.Fields(message))
            if (f.Number == field) return f.Payload;
        return default;
    }

    private static DateTimeOffset Time(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.MinValue;
}
