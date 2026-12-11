using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;

namespace Snow.Content.Social.Chat;

public sealed class ChatClient : IAsyncDisposable
{
    public const string Host = "rtm.tnt-ea.com";
    public const int Port = 9000;
    private const int LargestMessage = 16 * 1024 * 1024;
    private static readonly TimeSpan SignOutTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(20);

    private readonly Func<CancellationToken, Task<Stream>> _open;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ChatFrame>> _pending = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Stream? _stream;
    private Task? _reader, _heartbeat;
    private int _requestIndex, _lost;
    private volatile bool _leaving, _askedToReconnect;

    public ChatClient() : this(OpenAsync) { }

    internal ChatClient(Func<CancellationToken, Task<Stream>> open) => _open = open;

    public event Action<string, ChatMessage>? MessageReceived;

    public event Action<ChatInvite>? Invited;

    public event Action<ChatChannel>? Joined;

    public event Action<string>? ReadElsewhere;

    public event Action<ChatLoss>? Disconnected;

    public event Action<string>? MessageSkipped;

    private static async Task<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        SslStream? tls = null;
        try
        {
            await socket.ConnectAsync(Host, Port, cancellationToken).ConfigureAwait(false);
            tls = new SslStream(new NetworkStream(socket, ownsSocket: true));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Host }, cancellationToken).ConfigureAwait(false);
            return tls;
        }
        catch
        {
            if (tls is not null) await tls.DisposeAsync().ConfigureAwait(false);
            socket.Dispose();
            throw;
        }
    }

    public async Task ConnectAsync(string accessToken, string clientVersion, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ResponseTimeout);
        _stream = await _open(timeout.Token).ConfigureAwait(false);
        _reader = Task.Run(ReadLoopAsync, CancellationToken.None);
        var answer = await ControlAsync(ChatMessages.LoginRequestV3, ChatMessages.Login(accessToken, clientVersion), cancellationToken).ConfigureAwait(false);
        Expect(answer, social: false, ChatMessages.Success, "sign-in");
        _heartbeat = Task.Run(HeartbeatLoopAsync, CancellationToken.None);
    }

    public async Task<IReadOnlyList<ChatChannel>> ChannelsAsync(CancellationToken cancellationToken)
    {
        var answer = await ControlAsync(ChatMessages.ChatChannelsRequestV2, ChatMessages.Channels(), cancellationToken).ConfigureAwait(false);
        return ChatMessages.ReadChannels(Expect(answer, social: false, ChatMessages.ChatChannels, "conversation list"));
    }

    public async Task<IReadOnlyList<ChatMember>> MembersAsync(string channelId, CancellationToken cancellationToken)
    {
        var answer = await ControlAsync(ChatMessages.ChatMembersRequest, ChatMessages.Channel(channelId), cancellationToken).ConfigureAwait(false);
        return ChatMessages.ReadMembers(Expect(answer, social: false, ChatMessages.ChatMembers, "conversation members"));
    }

    public async Task<string?> InitiateAsync(string pd, CancellationToken cancellationToken)
    {
        var answer = await ControlAsync(ChatMessages.ChatInitiate, ChatMessages.Initiate(pd), cancellationToken).ConfigureAwait(false);
        return ChatMessages.ReadInitiated(Expect(answer, social: false, ChatMessages.Success, "new conversation"));
    }

    public async Task SubscribeAsync(string channelId, CancellationToken cancellationToken)
    {
        var answer = await SocialAsync(ChatMessages.SubscribeRequest, ChatMessages.Channel(channelId), cancellationToken).ConfigureAwait(false);
        Require(ChatMessages.ReadSubscribed(Expect(answer, social: true, ChatMessages.SubscribeResponse, "conversation")), "open the conversation");
    }

    public async Task<IReadOnlyList<ChatMessage>> HistoryAsync(string channelId, DateTimeOffset before, int count, CancellationToken cancellationToken)
    {
        var answer = await SocialAsync(ChatMessages.HistoryRequest, ChatMessages.History(channelId, before, count), cancellationToken).ConfigureAwait(false);
        var (result, messages) = ChatMessages.ReadHistory(Expect(answer, social: true, ChatMessages.HistoryResponse, "history"));
        Require(result, "load earlier messages");
        return messages;
    }

    public async Task<(string Id, DateTimeOffset Sent)> SendAsync(string channelId, string text, CancellationToken cancellationToken)
    {
        var answer = await SocialAsync(ChatMessages.PublishTextRequest, ChatMessages.Publish(channelId, text), cancellationToken).ConfigureAwait(false);
        var (result, id, sent) = ChatMessages.ReadPublished(Expect(answer, social: true, ChatMessages.PublishResponse, "message"));
        Require(result, "send the message");
        return (id, sent == DateTimeOffset.MinValue ? DateTimeOffset.UtcNow : sent);
    }

    public Task MarkReadAsync(string channelId, DateTimeOffset until, CancellationToken cancellationToken) =>
        Volatile.Read(ref _lost) != 0
            ? throw new ChatException("The chat connection is closed.")
            : WriteAsync(ChatMessages.Control(NextId(), ChatMessages.ChatChannelUpdate, ChatMessages.Read(channelId, until)), cancellationToken);

    private static ReadOnlyMemory<byte> Expect(ChatFrame answer, bool social, int body, string what)
    {
        if (answer.Social == social && answer.Body == body) return answer.Payload;
        if (!answer.Social && answer.Body == ChatMessages.Error) throw new ChatException($"EA's chat refused the {what}: {ChatMessages.ReadError(answer.Payload)}");
        throw new ChatException($"EA's chat answered the {what} request with something else ({answer.Body}).");
    }

    private static void Require(ChatResult result, string what)
    {
        if (!result.Ok) throw new ChatException($"EA's chat didn't {what}{(result.Error is { } error ? $": {error}" : ".")}");
    }

    private Task<ChatFrame> ControlAsync(int body, Action<Presence.ProtoWriter> build, CancellationToken cancellationToken) =>
        RequestAsync(id => ChatMessages.Control(id, body, build), cancellationToken);

    private Task<ChatFrame> SocialAsync(int body, Action<Presence.ProtoWriter> build, CancellationToken cancellationToken) =>
        RequestAsync(id => ChatMessages.Social(id, body, build), cancellationToken);

    private async Task<ChatFrame> RequestAsync(Func<string, byte[]> message, CancellationToken cancellationToken)
    {
        var id = NextId();
        var answer = new TaskCompletionSource<ChatFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            if (Volatile.Read(ref _lost) != 0) throw new ChatException("The chat connection is closed.");
            await WriteAsync(message(id), cancellationToken).ConfigureAwait(false);
            return await answer.Task.WaitAsync(ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) { throw new ChatException("EA's chat didn't answer."); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new ChatException("The chat connection is closed.");
        }
        finally { _pending.TryRemove(id, out _); }
    }

    private async Task WriteAsync(byte[] message, CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new InvalidOperationException("Not connected.");
        cancellationToken.ThrowIfCancellationRequested();
        var frame = new byte[4 + message.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, message.Length);
        message.CopyTo(frame, 4);
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await stream.WriteAsync(frame, _stop.Token).ConfigureAwait(false); }
        finally { _writing.Release(); }
    }

    private string NextId()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return $"c-{Interlocked.Increment(ref _requestIndex)}-{now}-{now}";
    }

    private async Task ReadLoopAsync()
    {
        var loss = new ChatLoss("EA's chat closed the connection.");
        try
        {
            var header = new byte[4];
            while (true)
            {
                await _stream!.ReadExactlyAsync(header, _stop.Token).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 0 or > LargestMessage) throw new InvalidDataException($"Bad chat message length {length}.");
                var message = new byte[length];
                await _stream.ReadExactlyAsync(message, _stop.Token).ConfigureAwait(false);
                if (Handle(message) is not { } end) continue;
                loss = end;
                _askedToReconnect = !end.ForcedOut;
                break;
            }
        }
        catch (EndOfStreamException) { }
        catch (Exception ex) { loss = new ChatLoss(ex.Message); }
        Volatile.Write(ref _lost, 1);
        foreach (var waiter in _pending.Values) waiter.TrySetException(new ChatException(loss.Reason ?? "The chat connection is closed."));
        if (!_leaving && !_stop.IsCancellationRequested) Disconnected?.Invoke(loss);
    }

    private ChatLoss? Handle(byte[] message)
    {
        try
        {
            var frame = ChatMessages.Open(message);
            if (frame.RequestId.Length > 0 && _pending.TryRemove(frame.RequestId, out var waiter))
            {
                waiter.TrySetResult(frame);
                return null;
            }
            return frame.Social ? HandleSocial(frame) : HandleControl(frame);
        }
        catch (Exception ex)
        {
            MessageSkipped?.Invoke($"Skipped a chat message Snow couldn't read: {ex.Message}");
            return null;
        }
    }

    private ChatLoss? HandleSocial(ChatFrame frame)
    {
        if (frame.Body == ChatMessages.ChannelMessage && ChatMessages.ReadChannelMessage(frame.Payload) is { } received)
            MessageReceived?.Invoke(received.ChannelId, received.Message);
        return null;
    }

    private ChatLoss? HandleControl(ChatFrame frame)
    {
        switch (frame.Body)
        {
            case ChatMessages.Notification:
                if (ChatMessages.ReadInvite(frame.Payload) is { } invite) Invited?.Invoke(invite);
                return null;
            case ChatMessages.UserMembershipChange:
                if (ChatMessages.ReadJoined(frame.Payload) is { } channel) Joined?.Invoke(channel);
                return null;
            case ChatMessages.SessionNotification:
                var (forcedOut, read, text) = ChatMessages.ReadSessionNotification(frame.Payload);
                if (read is not null) ReadElsewhere?.Invoke(read);
                return forcedOut ? new ChatLoss(text.Length > 0 ? text : "another session of this account ended it", ForcedOut: true) : null;
            case ChatMessages.ReconnectRequest:
                return new ChatLoss(null);
            case 0 or ChatMessages.Heartbeat or ChatMessages.Success:
                return null;
            default:
                MessageSkipped?.Invoke($"Chat message of kind {frame.Body} ignored{(frame.Body == ChatMessages.Error ? $": {ChatMessages.ReadError(frame.Payload)}" : "")}.");
                return null;
        }
    }

    private async Task HeartbeatLoopAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(HeartbeatInterval, _stop.Token).ConfigureAwait(false);
                await WriteAsync(ChatMessages.Control(NextId(), ChatMessages.Heartbeat, ChatMessages.Empty), _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    private async Task SignOutAsync()
    {
        if (_heartbeat is null || _reader is null || Volatile.Read(ref _lost) != 0 && !_askedToReconnect) return;
        _leaving = true;
        try
        {
            await WriteAsync(ChatMessages.Social(NextId(), ChatMessages.LogoutRequest, ChatMessages.Empty), CancellationToken.None).WaitAsync(SignOutTimeout).ConfigureAwait(false);
            await _reader.WaitAsync(SignOutTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException or OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await SignOutAsync().ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_stream is not null) await _stream.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(new[] { _reader, _heartbeat }.OfType<Task>()).ConfigureAwait(false);
        _stop.Dispose();
        _writing.Dispose();
    }
}
