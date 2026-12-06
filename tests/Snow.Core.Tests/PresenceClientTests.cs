using System.Buffers.Binary;
using System.Net;
using Snow.Content.Social.Presence;
using Xunit;

namespace Snow.Core.Tests;

public class ProtoReaderTests
{
    [Theory]
    [InlineData("0AFFFFFFFF07")]
    [InlineData("0AFFFFFFFFFFFFFFFFFF01")]
    [InlineData("0A0501")]
    [InlineData("09010203")]
    [InlineData("0D0102")]
    public void A_field_longer_than_the_message_is_refused(string hex) =>
        Assert.Throws<InvalidDataException>(() => ProtoReader.Fields(Convert.FromHexString(hex)).ToList());

    [Fact]
    public void Fixed_width_fields_inside_the_message_are_skipped()
    {
        var fields = ProtoReader.Fields(Convert.FromHexString("090102030405060708" + "0D01020304" + "1001")).ToList();
        Assert.Equal(2, Assert.Single(fields).Number);
    }
}

public class PresenceClientTests
{
    private const string Created =
        "0A25323438363138373033383A6F35336E795A733476676476554E4D6F31614B47557A316F435812430A411A8655E6CE9392C05968C267A65B60177BB6751CE7F2A42024EBC41C3DC9B93C8E6B6C75CDC7FCA466EB5415054FE2F3D1FAD08E7DB8A8654609F84FA82CAFE2CB";

    private const string FriendOnline =
        "0ADA010A0C0A0A32343237333935303739100122C7010A25323432373339353037393A79356D6C4C51644C4335546F534642356E4B677A4B5A4D64743910011A0C08ED83C2D80610F8A8ACFC02223B0A040A02454112260A2430316562303466352D616433662D376131632D666635362D3839326262323632623161341A040A025043220564652D44453A200A1A65615F6170702E70726573656E63654973496E76697369626C65120218003A210A1B65615F6170702E70726573656E6365417661696C6162696C69747912021801620C08ED83C2D80610F8A8ACFC02";

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void A_session_timestamp_out_of_range_reads_as_unknown(long seconds)
    {
        var notice = new ProtoWriter()
            .Message(1, n => n
                .Message(1, id => id.String(1, "2427395079"))
                .Bool(2, true)
                .Message(4, s => s.String(1, "2427395079:x").Bool(2, true).Message(3, t => t.Integer(1, seconds).Integer(2, -1))))
            .ToArray();

        var read = PresenceMessages.ReadNotice(notice);

        Assert.NotNull(read?.Session);
        Assert.Equal(DateTimeOffset.MinValue, read.Session.Updated);
    }

    [Fact]
    public async Task A_message_snow_cannot_read_is_skipped_and_the_stream_goes_on()
    {
        var handler = new FakePresenceService(_ => [.. Frame([0x0A, 0x02, 0x0A, 0xFF]), .. Frame(Convert.FromHexString(FriendOnline))]);
        var client = new PresenceClient(_ => Task.FromResult<string?>("token"), handler);
        var received = new TaskCompletionSource<FriendPresence>(TaskCreationOptions.RunContinuationsAsynchronously);
        var skipped = new List<string>();
        var lost = false;
        client.PresenceReceived += p => received.TrySetResult(p);
        client.NoticeSkipped += skipped.Add;
        client.Disconnected += _ => lost = true;
        try
        {
            await client.ConnectAsync(new OwnPresence(BasicPresence.Online), CancellationToken.None);

            var presence = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("2427395079", presence.Pd);
            Assert.Single(skipped);
            Assert.False(lost);
            Assert.Equal(1, handler.Streams);
        }
        finally { await client.DisposeAsync(); }
    }

    [Fact]
    public async Task A_failed_resubscribe_closes_the_reopened_stream_and_tries_again()
    {
        var secondStreamClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new FakePresenceService(_ => [], streamOpenFor: n => n == 1 ? TimeSpan.FromSeconds(2) : null,
            onStreamClosed: n => { if (n == 2) secondStreamClosed.TrySetResult(); }, failSubscribe: n => n == 2);
        var client = new PresenceClient(_ => Task.FromResult<string?>("token"), handler);
        var lost = false;
        client.Disconnected += _ => lost = true;
        try
        {
            await client.ConnectAsync(new OwnPresence(BasicPresence.Online), CancellationToken.None);
            await client.SubscribeToFriendsAsync(CancellationToken.None);

            await secondStreamClosed.Task.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(2, handler.Subscribes);
            Assert.False(lost);
        }
        finally { await client.DisposeAsync(); }
    }

    private static byte[] Frame(byte[] message)
    {
        var frame = new byte[5 + message.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1), message.Length);
        message.CopyTo(frame, 5);
        return frame;
    }

    private sealed class FakePresenceService(
        Func<int, byte[]> stream, Func<int, TimeSpan?>? streamOpenFor = null, Action<int>? onStreamClosed = null, Func<int, bool>? failSubscribe = null)
        : HttpMessageHandler
    {
        private int _streams, _subscribes;

        public int Streams => _streams;

        public int Subscribes => _subscribes;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            switch (request.RequestUri!.AbsolutePath.Split('/')[^1])
            {
                case "CreatePresenceSession":
                    return Task.FromResult(Ok(new MemoryStream(Frame(Convert.FromHexString(Created)))));
                case "ConnectToPresenceSession":
                    var opened = Interlocked.Increment(ref _streams);
                    return Task.FromResult(Ok(new HeldStream(stream(opened), streamOpenFor?.Invoke(opened), () => onStreamClosed?.Invoke(opened))));
                case "SubscribeToFriendsPresence":
                    var subscribed = Interlocked.Increment(ref _subscribes);
                    return Task.FromResult(failSubscribe?.Invoke(subscribed) == true
                        ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                        : Ok(new MemoryStream()));
                default:
                    return Task.FromResult(Ok(new MemoryStream()));
            }
        }

        private static HttpResponseMessage Ok(Stream body)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
            response.Headers.TryAddWithoutValidation("grpc-status", "0");
            return response;
        }
    }

    private sealed class HeldStream(byte[] data, TimeSpan? openFor, Action closed) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < data.Length)
            {
                var n = Math.Min(buffer.Length, data.Length - _position);
                data.AsMemory(_position, n).CopyTo(buffer);
                _position += n;
                return n;
            }
            try { await Task.Delay(openFor ?? Timeout.InfiniteTimeSpan, cancellationToken); }
            catch (OperationCanceledException) { closed(); throw; }
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
