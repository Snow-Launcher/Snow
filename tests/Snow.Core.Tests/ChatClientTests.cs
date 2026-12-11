using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Snow.Content.Social.Chat;
using Snow.Content.Social.Presence;
using Xunit;

namespace Snow.Core.Tests;

public class ChatMessagesTests
{
    [Fact]
    public void A_control_message_and_a_channel_message_are_told_apart()
    {
        var control = ChatMessages.Open(ChatMessages.Control("c-1", ChatMessages.ChatMembersRequest, ChatMessages.Channel("ch")));
        var social = ChatMessages.Open(ChatMessages.Social("c-2", ChatMessages.HistoryRequest, ChatMessages.Channel("ch")));

        Assert.Equal((false, "c-1", ChatMessages.ChatMembersRequest), (control.Social, control.RequestId, control.Body));
        Assert.Equal((true, "c-2", ChatMessages.HistoryRequest), (social.Social, social.RequestId, social.Body));
    }

    [Fact]
    public void A_history_request_has_the_bytes_ea_expects()
    {
        var at = new DateTimeOffset(2026, 12, 11, 20, 0, 0, 5, TimeSpan.Zero);

        var bytes = ChatMessages.Social("r", ChatMessages.HistoryRequest, ChatMessages.History("ch", at, 30));

        Assert.Equal("0A05" + "080B" + "120172" + "622E" + "0A026368" + "1218323032362D31322D31315432303A30303A30302E3030355A" + "181E" + "220C544558545F4D455353414745",
            Convert.ToHexString(bytes));
    }

    [Fact]
    public void A_sent_message_says_it_comes_from_the_ea_app_on_pc_and_keeps_its_line_breaks()
    {
        var fields = ProtoReader.Fields(ChatMessages.Open(ChatMessages.Social("r", ChatMessages.PublishTextRequest, ChatMessages.Publish("ch", "hi\r\nyou"))).Payload).ToList();

        Assert.Equal([1, 2, 3, 7], fields.Select(f => f.Number));
        Assert.Equal("hi(%!)you", fields[1].AsString());
        Assert.Equal(["EA", "PC", "01eb04f5-ad3f-7a1c-ff56-892bb262b1a4"],
            ProtoReader.Fields(fields[3].Payload).Select(f => ProtoReader.Fields(f.Payload).Single().AsString()));
    }

    [Theory]
    [InlineData("a(%!)b", "a\nb")]
    [InlineData("&#34;hi&#34; &amp; &lt;3", "\"hi\" & <3")]
    public void Received_text_is_unescaped(string sent, string shown) => Assert.Equal(shown, ChatMessages.Decode(sent));

    [Fact]
    public void An_invite_names_the_channel_and_its_members()
    {
        var invite = ChatMessages.ReadInvite(Notification("CHAT_INVITE",
            """{"from":{"playerId":"2"},"members":[{"playerId":"1","displayName":"me"},{"playerId":2,"displayName":"them"}],"channel":{"id":"ch","name":"x"}}"""));

        Assert.NotNull(invite);
        Assert.Equal(("ch", "2"), (invite.ChannelId, invite.FromPd));
        Assert.Equal([new ChatMember("1", "me"), new ChatMember("2", "them")], invite.Members);
    }

    [Theory]
    [InlineData("FRIEND_INVITE_USER", "{}")]
    [InlineData("CHAT_INVITE", "not json")]
    [InlineData("CHAT_INVITE", "{\"members\":[]}")]
    [InlineData("CHAT_INVITE", "[]")]
    public void Other_or_broken_notifications_are_no_invite(string type, string payload) => Assert.Null(ChatMessages.ReadInvite(Notification(type, payload)));

    [Fact]
    public void A_quick_message_without_text_shows_its_emoji()
    {
        var received = ChatMessages.ReadChannelMessage(new ProtoWriter().String(1, "m").String(2, "ch").String(3, "2026-12-11T20:00:00.000Z")
            .Message(5, t => t.String(1, "2").Varint(10, 3).Message(13, p => p.String(1, "Emoji").Message(2, v => v.String(1, "👍")))).ToArray());

        Assert.Equal("👍", received?.Message.Text);
    }

    private static byte[] Notification(string type, string payload) => new ProtoWriter().String(1, type).String(2, payload).ToArray();
}

public class ChatClientTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Messages_invites_and_reads_from_elsewhere_arrive_as_events()
    {
        await using var server = new FakeChat();
        await using var client = new ChatClient(server.OpenAsync);
        var message = Next<(string, ChatMessage)>(out var onMessage);
        var invite = Next<ChatInvite>(out var onInvite);
        var read = Next<string>(out var onRead);
        client.MessageReceived += (channel, m) => onMessage((channel, m));
        client.Invited += onInvite;
        client.ReadElsewhere += onRead;
        await client.ConnectAsync("token", "snow", None);

        await server.PushAsync(FakeChat.Message("m1", "ch", "2", "hello"));
        await server.PushAsync(ChatMessages.Control("", ChatMessages.Notification, w => w.String(1, "CHAT_INVITE").String(2, """{"channel":{"id":"new"}}""")));
        await server.PushAsync(ChatMessages.Control("", ChatMessages.SessionNotification, w => w.Varint(1, 5).Message(6, u => u.String(1, "ch"))));

        var (from, received) = await message;
        Assert.Equal(("ch", "m1", "2", "hello"), (from, received.Id, received.FromPd, received.Text));
        Assert.Equal("new", (await invite).ChannelId);
        Assert.Equal("ch", await read);
    }

    [Fact]
    public async Task Sending_returns_the_id_ea_gave_the_message()
    {
        await using var server = new FakeChat();
        await using var client = new ChatClient(server.OpenAsync);
        await client.ConnectAsync("token", "snow", None);

        var (id, sent) = await client.SendAsync("ch", "hi", None);

        Assert.Equal("sent-1", id);
        Assert.Equal(2026, sent.Year);
    }

    [Fact]
    public async Task A_refused_message_says_why()
    {
        await using var server = new FakeChat { PublishError = "You can't message this player" };
        await using var client = new ChatClient(server.OpenAsync);
        await client.ConnectAsync("token", "snow", None);

        var refused = await Assert.ThrowsAsync<ChatException>(() => client.SendAsync("ch", "hi", None));

        Assert.Contains("You can't message this player", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_login_says_why()
    {
        await using var server = new FakeChat { LoginError = "SESSION_LIMIT" };
        await using var client = new ChatClient(server.OpenAsync);

        var refused = await Assert.ThrowsAsync<ChatException>(() => client.ConnectAsync("token", "snow", None));

        Assert.Contains("SESSION_LIMIT", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_snow_cannot_read_is_skipped_and_the_next_one_arrives()
    {
        await using var server = new FakeChat();
        await using var client = new ChatClient(server.OpenAsync);
        var message = Next<ChatMessage>(out var onMessage);
        var skipped = new ConcurrentQueue<string>();
        client.MessageReceived += (_, m) => onMessage(m);
        client.MessageSkipped += skipped.Enqueue;
        await client.ConnectAsync("token", "snow", None);

        await server.PushAsync([0x0A, 0xFF]);
        await server.PushAsync(FakeChat.Message("m1", "ch", "2", "still here"));

        Assert.Equal("still here", (await message).Text);
        Assert.Single(skipped);
    }

    [Fact]
    public async Task A_handler_that_fails_does_not_end_the_connection()
    {
        await using var server = new FakeChat();
        await using var client = new ChatClient(server.OpenAsync);
        var second = Next<ChatMessage>(out var onSecond);
        client.MessageReceived += (_, m) => { if (m.Id == "m1") throw new InvalidOperationException("broken"); onSecond(m); };
        await client.ConnectAsync("token", "snow", None);

        await server.PushAsync(FakeChat.Message("m1", "ch", "2", "one"));
        await server.PushAsync(FakeChat.Message("m2", "ch", "2", "two"));

        Assert.Equal("m2", (await second).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Being_thrown_out_or_asked_to_reconnect_ends_the_connection(bool forced)
    {
        await using var server = new FakeChat();
        await using var client = new ChatClient(server.OpenAsync);
        var lost = Next<ChatLoss>(out var onLost);
        client.Disconnected += onLost;
        await client.ConnectAsync("token", "snow", None);

        await server.PushAsync(forced
            ? ChatMessages.Control("", ChatMessages.SessionNotification, w => w.Varint(1, 2))
            : ChatMessages.Control("", ChatMessages.ReconnectRequest, w => w.String(1, "key")));

        Assert.Equal(forced, (await lost).ForcedOut);
        await Assert.ThrowsAsync<ChatException>(() => client.ChannelsAsync(None));
    }

    [Fact]
    public async Task A_reconnect_request_still_signs_out_so_the_session_is_freed()
    {
        await using var server = new FakeChat();
        await using (var client = new ChatClient(server.OpenAsync))
        {
            var lost = Next<ChatLoss>(out var onLost);
            client.Disconnected += onLost;
            await client.ConnectAsync("token", "snow", None);
            await server.PushAsync(ChatMessages.Control("", ChatMessages.ReconnectRequest, w => w.String(1, "key")));
            await lost;
            await Assert.ThrowsAsync<ChatException>(() => client.MarkReadAsync("ch", DateTimeOffset.UtcNow, None));
        }

        Assert.True(SpinWait.SpinUntil(() => server.SignedOut, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Closing_signs_out_without_reporting_a_loss()
    {
        await using var server = new FakeChat();
        var lost = false;
        await using (var client = new ChatClient(server.OpenAsync))
        {
            client.Disconnected += _ => lost = true;
            await client.ConnectAsync("token", "snow", None);
        }

        Assert.True(server.SignedOut);
        Assert.False(lost);
    }

    [Theory]
    [InlineData(0, "2", null, 1)]
    [InlineData(0, "2", -1, 1)]
    [InlineData(0, "2", 1, 0)]
    [InlineData(4, "2", -1, 4)]
    [InlineData(4, "1", -1, 0)]
    public void A_chat_with_a_newer_message_from_them_is_unread(int counted, string from, int? readMinutesAfter, int expected)
    {
        var sent = new DateTimeOffset(2026, 12, 11, 21, 0, 0, TimeSpan.Zero);
        var channel = new ChatChannel("ch", ChatChannel.Invite, counted, new ChatMessage("", from, "them", "hi", sent))
        {
            ReadUntil = readMinutesAfter is { } m ? sent.AddMinutes(m) : null,
        };

        Assert.Equal(expected, channel.UnreadFor("1"));
    }

    private static Task<T> Next<T>(out Action<T> arrived)
    {
        var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        arrived = value => source.TrySetResult(value);
        return source.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class FakeChat : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly SemaphoreSlim _writing = new(1, 1);
        private TcpClient? _client;
        private Task? _answering;

        public string? PublishError { get; init; }

        public string? LoginError { get; init; }

        public bool SignedOut { get; private set; }

        public async Task<Stream> OpenAsync(CancellationToken cancellationToken)
        {
            _listener.Start();
            var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)_listener.LocalEndpoint, cancellationToken);
            _client = await _listener.AcceptTcpClientAsync(cancellationToken);
            _answering = AnswerAsync(_client.GetStream());
            return client.GetStream();
        }

        public async Task PushAsync(byte[] message)
        {
            var frame = new byte[4 + message.Length];
            BinaryPrimitives.WriteInt32BigEndian(frame, message.Length);
            message.CopyTo(frame, 4);
            await _writing.WaitAsync();
            try { await _client!.GetStream().WriteAsync(frame); }
            finally { _writing.Release(); }
        }

        public static byte[] Message(string id, string channel, string from, string text) =>
            new ProtoWriter().Message(1, h => h.Varint(1, 6)).Message(ChatMessages.ChannelMessage, m => m
                .String(1, id).String(2, channel).String(3, "2026-12-11T20:00:00.000Z").Varint(4, 1)
                .Message(5, t => t.String(1, from).String(2, "them").String(3, text))).ToArray();

        private async Task AnswerAsync(NetworkStream stream)
        {
            try
            {
                var header = new byte[4];
                while (true)
                {
                    await stream.ReadExactlyAsync(header);
                    var message = new byte[BinaryPrimitives.ReadInt32BigEndian(header)];
                    await stream.ReadExactlyAsync(message);
                    var asked = ChatMessages.Open(message);
                    if (!asked.Social && asked.Body == ChatMessages.LoginRequestV3)
                        await PushAsync(LoginError is { } error
                            ? ChatMessages.Control(asked.RequestId, ChatMessages.Error, w => w.String(1, error))
                            : ChatMessages.Control(asked.RequestId, ChatMessages.Success, w => w.Message(3, l => l.String(1, "key"))));
                    if (asked.Social && asked.Body == ChatMessages.LogoutRequest)
                    {
                        SignedOut = true;
                        _client!.Dispose();
                        return;
                    }
                    if (asked.Social && asked.Body == ChatMessages.PublishTextRequest)
                        await PushAsync(new ProtoWriter().Message(1, h => h.Varint(1, 5).String(2, asked.RequestId)).Message(ChatMessages.PublishResponse, p =>
                        {
                            if (PublishError is { } refused) p.String(2, "NOT_ALLOWED").String(3, refused);
                            else p.Bool(1, true).String(4, "sent-1").String(5, "2026-12-11T20:00:00.000Z");
                        }).ToArray());
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            _client?.Dispose();
            _listener.Stop();
            if (_answering is not null) await _answering;
            _writing.Dispose();
        }
    }
}
