using Snow.Content.Social.Chat;

namespace Snow.App;

public sealed record ChatConversation(string Pd, string Name, string? ChannelId, IReadOnlyList<ChatMessage> Messages, int Unread, bool Loaded, bool HasEarlier)
{
    public DateTimeOffset? LastSent { get; init; }

    public bool HasMessages => LastSent is not null || Messages.Count > 0;

    public DateTimeOffset? Newest => Messages is [.., var newest] && !(newest.Sent < LastSent) ? newest.Sent : LastSent;
}

public sealed class ChatBook
{
    private readonly Dictionary<string, ChatConversation> _byPd = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pdByChannel = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public event Action<string>? Changed;

    public ChatConversation? Get(string pd)
    {
        lock (_gate) return _byPd.GetValueOrDefault(pd);
    }

    public IReadOnlyList<ChatConversation> All
    {
        get { lock (_gate) return _byPd.Values.ToList(); }
    }

    public string? PdOf(string channelId)
    {
        lock (_gate) return _pdByChannel.GetValueOrDefault(channelId);
    }

    public ChatConversation Learn(string pd, string? name, string? channelId, int? unread = null, DateTimeOffset? lastSent = null)
    {
        ChatConversation now;
        lock (_gate)
        {
            var before = _byPd.GetValueOrDefault(pd);
            now = (before ?? new ChatConversation(pd, "", null, [], 0, Loaded: false, HasEarlier: false)) with { };
            if (!string.IsNullOrEmpty(name)) now = now with { Name = name };
            if (channelId is not null && channelId != now.ChannelId)
            {
                _pdByChannel[channelId] = pd;
                now = now with { ChannelId = channelId, Loaded = false, HasEarlier = false };
            }
            if (unread is { } count) now = now with { Unread = count };
            if (lastSent is not null) now = now with { LastSent = lastSent };
            if (now == before) return now;
            _byPd[pd] = now;
        }
        Changed?.Invoke(pd);
        return now;
    }

    public bool Receive(string pd, ChatMessage message, bool counts)
    {
        lock (_gate)
        {
            if (!_byPd.TryGetValue(pd, out var c) || message.Id.Length > 0 && c.Messages.Any(m => m.Id == message.Id)) return false;
            _byPd[pd] = c with { Messages = Sorted(c.Messages.Append(message)), Unread = counts ? c.Unread + 1 : c.Unread };
        }
        Changed?.Invoke(pd);
        return true;
    }

    public void Latest(string pd, IReadOnlyList<ChatMessage> messages, bool full)
    {
        lock (_gate)
        {
            if (!_byPd.TryGetValue(pd, out var c)) return;
            var meets = !full || messages.Any(m => c.Messages.Any(k => k.Id == m.Id));
            var start = messages.Count > 0 ? messages.Min(m => m.Sent) : DateTimeOffset.MinValue;
            var kept = meets ? c.Messages : c.Messages.Where(m => m.Sent > start).ToList();
            _byPd[pd] = c with { Messages = Merged(kept, messages), Loaded = true, HasEarlier = c.Loaded && meets ? c.HasEarlier : full };
        }
        Changed?.Invoke(pd);
    }

    public void Earlier(string pd, IReadOnlyList<ChatMessage> messages, bool full)
    {
        lock (_gate)
        {
            if (!_byPd.TryGetValue(pd, out var c)) return;
            var merged = Merged(c.Messages, messages);
            _byPd[pd] = c with { HasEarlier = full && merged.Count > c.Messages.Count, Messages = merged };
        }
        Changed?.Invoke(pd);
    }

    public bool Read(string pd)
    {
        lock (_gate)
        {
            if (!_byPd.TryGetValue(pd, out var c) || c.Unread == 0) return false;
            _byPd[pd] = c with { Unread = 0 };
        }
        Changed?.Invoke(pd);
        return true;
    }

    private static List<ChatMessage> Merged(IEnumerable<ChatMessage> known, IEnumerable<ChatMessage> added)
    {
        var all = known.ToList();
        var ids = all.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        all.AddRange(added.Where(m => ids.Add(m.Id)));
        return Sorted(all);
    }

    private static List<ChatMessage> Sorted(IEnumerable<ChatMessage> messages) => messages.OrderBy(m => m.Sent).ToList();
}
