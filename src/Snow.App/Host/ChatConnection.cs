using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using Snow.Content.Social;
using Snow.Content.Social.Chat;

namespace Snow.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "Only owns SemaphoreSlims used through WaitAsync, which allocate no handle to free.")]
public sealed class ChatConnection
{
    private const int PageSize = 30;
    private const int MembersAtOnce = 8;
    private static readonly TimeSpan InviteTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BetweenReads = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AfterForcedOut = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ShortestDelay = TimeSpan.FromSeconds(10), LongestDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LastedLongEnough = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan BetweenAlerts = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstMessagesWithin = TimeSpan.FromMinutes(5);
    private const long RulesKeptMs = 2000;

    private readonly SnowSession _session;
    private readonly IReporter _reporter;
    private readonly CancellationToken _stop;
    private readonly SemaphoreSlim _switching = new(1, 1), _starting = new(1, 1), _learning = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _toMarkRead = new(StringComparer.Ordinal);
    private readonly MessageAlerts _alerts;
    private bool _markingRead;
    private volatile Link? _link;
    private volatile string? _viewing;
    private Task? _loop;
    private CancellationTokenSource? _loopStop;

    private readonly ISettingsStore _settings;
    private volatile People? _people;
    private volatile Rules? _rules;

    private sealed record Rules(SnowSettings Settings, long At);

    private sealed record Link(ChatClient Client, string MyPd);

    private sealed record People(string? MyPd, IReadOnlyDictionary<string, string> Friends, IReadOnlySet<string> Blocked)
    {
        public static People From(FriendsOverview o) => new(o.MyPd,
            o.Friends.DistinctBy(f => f.Pd).ToDictionary(f => f.Pd, f => f.DisplayName, StringComparer.Ordinal),
            o.Blocked.Select(b => b.Pd).ToHashSet(StringComparer.Ordinal));
    }

    internal ChatConnection(SnowSession session, ISettingsStore settings, Notifications notifications, IReporter reporter, CancellationToken stop)
    {
        (_session, _settings, _reporter, _stop) = (session, settings, reporter, stop);
        _alerts = new MessageAlerts((pd, name, text) => notifications.Show(NotificationKind.Messages, name, text, pd), pd => Book.Get(pd)?.Unread > 0,
            problem => reporter.Info($"Couldn't show a message notification: {problem}"), BetweenAlerts, stop);
    }

    private SnowSettings Settings
    {
        get
        {
            if (_rules is { } known && Environment.TickCount64 - known.At < RulesKeptMs) return known.Settings;
            var now = new Rules(_settings.Load(), Environment.TickCount64);
            _rules = now;
            return now.Settings;
        }
    }

    private void Change(Func<SnowSettings, SnowSettings> change)
    {
        try { _settings.Update(change); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _reporter.Warn($"Couldn't save a chat setting: {ex.Message}"); }
        _rules = null;
    }

    private string KeyOf(string pd) => $"{_people?.MyPd}:{pd}";

    public void UpdatePeople(FriendsOverview overview)
    {
        if (_people is { } known && known.MyPd == overview.MyPd) _people = People.From(overview);
    }

    public bool Allows(string pd)
    {
        if (_people is not { } people || people.Blocked.Contains(pd)) return false;
        if (people.Friends.ContainsKey(pd)) return true;
        var settings = Settings;
        return !settings.MessagesFromFriendsOnly || settings.MessagedPlayers.Contains(KeyOf(pd));
    }

    public void CloseChat(string pd)
    {
        MarkRead(pd);
        var (key, until) = (KeyOf(pd), Book.Get(pd)?.Newest ?? DateTimeOffset.UtcNow);
        Change(s => s with { ClosedChats = new Dictionary<string, DateTimeOffset>(s.ClosedChats) { [key] = until } });
    }

    public void ReopenChat(string pd)
    {
        var key = KeyOf(pd);
        if (!Settings.ClosedChats.ContainsKey(key)) return;
        Change(s => s with { ClosedChats = s.ClosedChats.Where(c => c.Key != key).ToDictionary(c => c.Key, c => c.Value) });
    }

    public bool IsClosed(string pd) =>
        Settings.ClosedChats.TryGetValue(KeyOf(pd), out var until) && !(Book.Get(pd)?.Newest > until);

    private void RememberMessaged(string pd)
    {
        var key = KeyOf(pd);
        if (_people?.Friends.ContainsKey(pd) == true || Settings.MessagedPlayers.Contains(key)) return;
        Change(s => s.MessagedPlayers.Contains(key) ? s : s with { MessagedPlayers = [.. s.MessagedPlayers, key] });
    }

    public ChatBook Book { get; } = new();

    public bool Connected => _link is not null;

    public event Action? ConnectedChanged;

    public string? Viewing { get => _viewing; set => _viewing = value; }

    private volatile string? _opened;

    public string? Opened { get => _opened; set => _opened = value; }

    public void MarkViewed()
    {
        if (_viewing is { } pd && Book.Get(pd) is { Loaded: true }) MarkRead(pd);
    }

    internal async Task SetEnabledAsync(bool on)
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            if (on == (_loop is not null)) return;
            if (on)
            {
                _loopStop = CancellationTokenSource.CreateLinkedTokenSource(_stop);
                var token = _loopStop.Token;
                _loop = Task.Run(() => LoopAsync(token), CancellationToken.None);
                return;
            }
            await _loopStop!.CancelAsync().ConfigureAwait(false);
            await _loop!.ConfigureAwait(false);
            _loop = null;
            _loopStop.Dispose();
            _loopStop = null;
        }
        finally { _switching.Release(); }
    }

    public async Task OpenAsync(string pd, string name)
    {
        var conversation = Book.Learn(pd, name, null);
        if (!conversation.Loaded && _link is { } link && conversation.ChannelId is { } channel) await LoadLatestAsync(link, pd, channel, _stop).ConfigureAwait(false);
        MarkViewed();
    }

    public async Task LoadEarlierAsync(string pd)
    {
        if (_link is not { } link || Book.Get(pd) is not { ChannelId: { } channel, HasEarlier: true, Messages: [var oldest, ..] }) return;
        var page = await link.Client.HistoryAsync(channel, oldest.Sent.AddMilliseconds(-1), PageSize, _stop).ConfigureAwait(false);
        Book.Earlier(pd, page, page.Count >= PageSize);
    }

    public async Task SendAsync(string pd, string name, string text)
    {
        var link = _link ?? throw new ChatException("Chat isn't connected right now.");
        Book.Learn(pd, name, null);
        var channel = Book.Get(pd)?.ChannelId ?? await StartAsync(link, pd, _stop).ConfigureAwait(false);
        var (id, sent) = await link.Client.SendAsync(channel, text, _stop).ConfigureAwait(false);
        Book.Receive(pd, new ChatMessage(id, link.MyPd, "", text.ReplaceLineEndings("\n"), sent), counts: false);
        RememberMessaged(pd);
        TellRead(pd, sent);
    }

    public void MarkRead(string pd)
    {
        var seen = Book.Get(pd)?.Newest;
        if (Book.Read(pd)) TellRead(pd, seen);
    }

    private void TellRead(string pd, DateTimeOffset? newest)
    {
        var until = newest?.AddMilliseconds(1) ?? DateTimeOffset.UtcNow;
        lock (_toMarkRead)
        {
            if (!_toMarkRead.TryGetValue(pd, out var known) || known < until) _toMarkRead[pd] = until;
        }
        SendReads();
    }

    private void SendReads()
    {
        lock (_toMarkRead)
        {
            if (_markingRead || _toMarkRead.Count == 0 || _link is null) return;
            _markingRead = true;
        }
        _ = MarkReadLoopAsync();
    }

    private bool IsReadUntil(string pd, DateTimeOffset? sent)
    {
        lock (_toMarkRead) return _toMarkRead.TryGetValue(pd, out var until) && sent < until;
    }

    private async Task MarkReadLoopAsync()
    {
        while (true)
        {
            string pd;
            DateTimeOffset until;
            Link link;
            lock (_toMarkRead)
            {
                if (_toMarkRead.Count == 0 || _stop.IsCancellationRequested || _link is not { } now) { _markingRead = false; return; }
                link = now;
                (pd, until) = _toMarkRead.First();
            }
            try
            {
                if (Book.Get(pd) is { ChannelId: { } channel }) await link.Client.MarkReadAsync(channel, until, _stop).ConfigureAwait(false);
                lock (_toMarkRead)
                {
                    if (_toMarkRead.TryGetValue(pd, out var still) && still == until) _toMarkRead.Remove(pd);
                }
            }
            catch (Exception ex) when (IsExpected(ex)) { }
            try { await Task.Delay(BetweenReads, _stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
    }

    private async Task<string> StartAsync(Link link, string pd, CancellationToken cancellationToken)
    {
        await _starting.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Book.Get(pd)?.ChannelId is { } known) return known;
            var invited = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnInvited(ChatInvite invite)
            {
                if (invite.Members.Count == 2 && invite.Members.Any(m => m.Pd == pd)) invited.TrySetResult(invite.ChannelId);
            }
            link.Client.Invited += OnInvited;
            try
            {
                var channel = await link.Client.InitiateAsync(pd, cancellationToken).ConfigureAwait(false)
                              ?? await invited.Task.WaitAsync(InviteTimeout, cancellationToken).ConfigureAwait(false);
                await link.Client.SubscribeAsync(channel, cancellationToken).ConfigureAwait(false);
                Book.Learn(pd, null, channel);
                await TryLoadLatestAsync(link, pd, channel, cancellationToken).ConfigureAwait(false);
                return channel;
            }
            catch (TimeoutException) { throw new ChatException("EA's chat didn't open the conversation."); }
            finally { link.Client.Invited -= OnInvited; }
        }
        finally { _starting.Release(); }
    }

    private async Task LoadLatestAsync(Link link, string pd, string channel, CancellationToken cancellationToken)
    {
        var page = await link.Client.HistoryAsync(channel, DateTimeOffset.UtcNow, PageSize, cancellationToken).ConfigureAwait(false);
        Book.Latest(pd, page, page.Count >= PageSize);
    }

    private async Task TryLoadLatestAsync(Link link, string pd, string channel, CancellationToken cancellationToken)
    {
        try { await LoadLatestAsync(link, pd, channel, cancellationToken).ConfigureAwait(false); }
        catch (ChatException ex) { _reporter.Info($"Chat history unavailable: {ex.Message}"); }
    }

    private async Task<string?> LearnAsync(Link link, ChatChannel channel, IReadOnlyList<ChatMember>? members, bool listed, CancellationToken cancellationToken)
    {
        members ??= await link.Client.MembersAsync(channel.Id, cancellationToken).ConfigureAwait(false);
        if (members.Count != 2 || members.FirstOrDefault(m => m.Pd != link.MyPd) is not { } other || _people?.Blocked.Contains(other.Pd) == true) return null;
        await link.Client.SubscribeAsync(channel.Id, cancellationToken).ConfigureAwait(false);
        Book.Learn(other.Pd, _people?.Friends.GetValueOrDefault(other.Pd) ?? other.Name, channel.Id,
            !listed ? null : IsReadUntil(other.Pd, channel.Last?.Sent) ? 0 : channel.UnreadFor(link.MyPd), channel.Last?.Sent);
        return other.Pd;
    }

    private async Task LearnInBackgroundAsync(Link link, ChatChannel channel, IReadOnlyList<ChatMember>? members, ChatMessage? message, CancellationToken stop)
    {
        try
        {
            await _learning.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                if (Book.PdOf(channel.Id) is null && await LearnAsync(link, channel, members is { Count: > 0 } ? members : null, listed: false, stop).ConfigureAwait(false) is { } pd)
                    await TakeFirstMessagesAsync(link, pd, channel.Id, stop).ConfigureAwait(false);
            }
            finally { _learning.Release(); }
            if (message is not null && Book.PdOf(channel.Id) is not null) Receive(link, channel.Id, message, stop);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (!stop.IsCancellationRequested) _reporter.Warn($"Couldn't open a new chat: {ex.Message}");
        }
    }

    private async Task TakeFirstMessagesAsync(Link link, string pd, string channel, CancellationToken stop)
    {
        try
        {
            var page = await link.Client.HistoryAsync(channel, DateTimeOffset.UtcNow, PageSize, stop).ConfigureAwait(false);
            foreach (var message in FirstMessages(page, link.MyPd)) Receive(link, channel, message, stop);
            Book.Latest(pd, page, page.Count >= PageSize);
        }
        catch (ChatException ex) { _reporter.Info($"Chat history unavailable: {ex.Message}"); }
    }

    internal static IReadOnlyList<ChatMessage> FirstMessages(IReadOnlyList<ChatMessage> page, string myPd)
    {
        var newestFirst = page.OrderByDescending(m => m.Sent).ToList();
        var first = newestFirst.TakeWhile(m => m.FromPd != myPd && m.Sent >= newestFirst[0].Sent - FirstMessagesWithin).ToList();
        first.Reverse();
        return first;
    }

    private void Receive(Link link, string channelId, ChatMessage message, CancellationToken stop)
    {
        if (Book.PdOf(channelId) is not { } pd)
        {
            _ = LearnInBackgroundAsync(link, new ChatChannel(channelId, ChatChannel.Invite, 0, null), null, message, stop);
            return;
        }
        var mine = message.FromPd == link.MyPd;
        if (!mine && !Allows(pd)) return;
        if (!Book.Receive(pd, message, counts: !mine)) return;
        if (mine) return;
        if (_viewing == pd) { MarkRead(pd); return; }
        var name = Book.Get(pd)?.Name is { Length: > 0 } known ? known : message.FromName;
        _alerts.Add(pd, name, Preview(message.Text));
    }

    internal static string Preview(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= 140) return line;
        return line[..(char.IsHighSurrogate(line[138]) ? 138 : 139)].TrimEnd() + "…";
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        var delay = ShortestDelay;
        while (!stop.IsCancellationRequested)
        {
            var lost = new TaskCompletionSource<ChatLoss>(TaskCreationOptions.RunContinuationsAsynchronously);
            var client = new ChatClient();
            try
            {
                var token = await _session.GetAccessTokenAsync(stop).ConfigureAwait(false) ?? throw new ChatException("not signed in");
                using var sal = await _session.CreateSalAsync(stop).ConfigureAwait(false) ?? throw new ChatException("not signed in");
                var people = await new FriendsService(sal).GetAsync(stop).ConfigureAwait(false);
                var link = new Link(client, people.MyPd ?? throw new ChatException("EA didn't say who you are"));
                _people = People.From(people);
                if (_opened is { } opened) ReopenChat(opened);

                client.Disconnected += loss => lost.TrySetResult(loss);
                client.MessageSkipped += _reporter.Info;
                await client.ConnectAsync(token, ClientVersion, stop).ConfigureAwait(false);
                client.MessageReceived += (channel, message) => Receive(link, channel, message, stop);
                client.Invited += invite => _ = LearnInBackgroundAsync(link, new ChatChannel(invite.ChannelId, ChatChannel.Invite, 0, null), invite.Members, null, stop);
                client.Joined += channel => { if (channel.IsDirect) _ = LearnInBackgroundAsync(link, channel, null, null, stop); };
                client.ReadElsewhere += channel => { if (Book.PdOf(channel) is { } pd) Book.Read(pd); };

                var conversations = await CatchUpAsync(link, stop).ConfigureAwait(false);
                _link = link;
                ConnectedChanged?.Invoke();
                _reporter.Info($"Chat: connected ({conversations} {(conversations == 1 ? "conversation" : "conversations")}).");
                MarkViewed();
                SendReads();

                var connected = Stopwatch.StartNew();
                var loss = await lost.Task.WaitAsync(stop).ConfigureAwait(false);
                if (connected.Elapsed > LastedLongEnough) delay = ShortestDelay;
                if (loss.ForcedOut) delay = AfterForcedOut;
                if (loss.Reason is { } reason) _reporter.Info($"Chat connection lost: {reason} Reconnecting in {delay.TotalSeconds:0} s.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { _reporter.Info($"Chat unavailable ({ex.Message}); retrying in {delay.TotalSeconds:0} s."); }
            finally
            {
                if (_link is not null)
                {
                    _link = null;
                    ConnectedChanged?.Invoke();
                }
                await client.DisposeAsync().ConfigureAwait(false);
            }
            try { await Task.Delay(delay, stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
            delay = delay * 2 < LongestDelay ? delay * 2 : LongestDelay;
        }
    }

    private async Task<int> CatchUpAsync(Link link, CancellationToken stop)
    {
        var channels = (await link.Client.ChannelsAsync(stop).ConfigureAwait(false)).Where(c => c.IsDirect).ToList();
        var opened = 0;
        foreach (var some in channels.Chunk(MembersAtOnce))
        {
            var learned = await Task.WhenAll(some.Select(c => LearnOrSkipAsync(link, c, stop))).ConfigureAwait(false);
            opened += learned.Count(pd => pd is not null);
        }
        foreach (var c in Book.All.Where(c => c.Loaded || c.Pd == _opened))
            if (c.ChannelId is { } channel) await TryLoadLatestAsync(link, c.Pd, channel, stop).ConfigureAwait(false);
        return opened;
    }

    private async Task<string?> LearnOrSkipAsync(Link link, ChatChannel channel, CancellationToken stop)
    {
        try { return await LearnAsync(link, channel, null, listed: true, stop).ConfigureAwait(false); }
        catch (ChatException ex)
        {
            _reporter.Info($"Skipped a chat: {ex.Message}");
            return null;
        }
    }

    private static string ClientVersion =>
        JsonSerializer.Serialize(new { clientType = "Client", version = $"snow-{typeof(ChatConnection).Assembly.GetName().Version?.ToString(3) ?? "0"}", integrations = "" });

    public static bool IsExpected(Exception ex) =>
        ex is ChatException or HttpRequestException or IOException or SocketException or AuthenticationException or OperationCanceledException or ObjectDisposedException
            or NotSignedInException or InvalidOperationException;
}
