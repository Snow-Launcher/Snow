namespace Snow.Content.Social.Chat;

public sealed record ChatMessage(string Id, string FromPd, string FromName, string Text, DateTimeOffset Sent);

public sealed record ChatMember(string Pd, string Name);

public sealed record ChatChannel(string Id, int Type, int Unread, ChatMessage? Last)
{
    public const int Invite = 2;

    public static ChatChannel Direct(string id) => new(id, Invite, 0, null);

    public bool IsDirect => Type == Invite;

    public DateTimeOffset? ReadUntil { get; init; }

    public int UnreadFor(string myPd)
    {
        if (Last is not { } last) return Unread;
        if (last.FromPd == myPd) return 0;
        return Unread == 0 && (ReadUntil is not { } read || last.Sent > read) ? 1 : Unread;
    }
}

public sealed record ChatInvite(string ChannelId, IReadOnlyList<ChatMember> Members);

public sealed record ChatLoss(string? Reason, bool ForcedOut = false);

public sealed class ChatException(string message) : Exception(message);
