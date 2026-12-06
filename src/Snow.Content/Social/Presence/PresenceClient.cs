using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using Snow.Content.Library;

namespace Snow.Content.Social.Presence;

public sealed class PresenceClient : IAsyncDisposable
{
    public const string Host = "https://api.k.social.ea.com";
    private const string Service = "/eadp.social.presence.v1.PresenceService/";
    private const string GetProductMethod = "/eadp.crossplaycontentmart.v1.CrossplayContentMartService/GetProduct";
    private const int StatusNotFound = 5, StatusPermissionDenied = 7, StatusUnauthenticated = 16;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ShortStream = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StreamSettle = TimeSpan.FromSeconds(1.5);

    private readonly Func<CancellationToken, Task<string?>> _accessToken;
    private readonly Func<string?>? _language;

    private string? Locale() => PresenceMessages.Locale(_language?.Invoke());
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _stop = new();
    private readonly PresenceTracker _tracker = new();
    private readonly HashSet<string> _players = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lookedUp = new(StringComparer.OrdinalIgnoreCase);
    private OwnPresence _presence = new(BasicPresence.Invisible);
    private PresenceSessionCreated? _session;
    private Task? _stream;
    private bool _friends;
    private int _sequence;

    public PresenceClient(Func<CancellationToken, Task<string?>> accessToken, HttpMessageHandler? handler = null, Func<string?>? language = null)
    {
        _accessToken = accessToken;
        _language = language;
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            KeepAlivePingDelay = TimeSpan.FromSeconds(60),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(20),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public event Action<FriendPresence>? PresenceReceived;

    public event Action<string?>? Disconnected;

    public event Action<string>? NoticeSkipped;

    public string? SessionId => _session?.SessionId;

    public DateTimeOffset LastReceived { get; private set; }

    public async Task ConnectAsync(OwnPresence presence, CancellationToken cancellationToken)
    {
        _presence = presence;
        var created = await CallAsync("CreatePresenceSession", PresenceMessages.CreateSession(Locale()), cancellationToken)
            .ConfigureAwait(false);
        _session = PresenceMessages.ReadCreated(created);
        _stream = Task.Run(() => StreamLoopAsync(_session.Token, _stop.Token), CancellationToken.None);
        await Task.WhenAny(_stream, Task.Delay(StreamSettle, cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (_stream.IsCompleted) throw new PresenceException("EA's presence service refused the connection.");
    }

    public async Task SubscribeToFriendsAsync(CancellationToken cancellationToken)
    {
        _friends = true;
        await CallAsync("SubscribeToFriendsPresence", PresenceMessages.WithToken(RequireToken()), cancellationToken).ConfigureAwait(false);
    }

    public async Task SubscribeToPlayerAsync(string pd, CancellationToken cancellationToken)
    {
        lock (_players) _players.Add(pd);
        await CallAsync("SubscribeToPlayerPresence", PresenceMessages.SubscribePlayer(RequireToken(), pd), cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPresenceAsync(OwnPresence presence, CancellationToken cancellationToken)
    {
        _presence = presence;
        await CallAsync("UpdatePresenceSession", PresenceMessages.WithPresence(RequireToken(), presence), cancellationToken).ConfigureAwait(false);
    }

    private byte[] RequireToken() => _session?.Token ?? throw new InvalidOperationException("Not connected.");

    private async Task StreamLoopAsync(byte[] token, CancellationToken stop)
    {
        string? reason = null;
        var shortStreams = 0;
        var reconnect = false;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var opened = DateTimeOffset.UtcNow;
                using var streamStop = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var reading = ReadStreamAsync(token, streamStop.Token);
                var ended = reconnect && await ResubscribeAsync(reading, stop).ConfigureAwait(false) is { } failure
                    ? await AbandonAsync(reading, streamStop, failure).ConfigureAwait(false)
                    : await reading.ConfigureAwait(false);
                if (stop.IsCancellationRequested) break;
                if (ended.Status is StatusNotFound or StatusPermissionDenied or StatusUnauthenticated)
                {
                    reason = ended.Message;
                    break;
                }
                shortStreams = DateTimeOffset.UtcNow - opened < ShortStream ? shortStreams + 1 : 0;
                if (shortStreams >= 3)
                {
                    reason = ended.Message ?? "EA's presence service keeps closing the connection.";
                    break;
                }
                await Task.Delay(TimeSpan.FromSeconds(1 + 5 * shortStreams), stop).ConfigureAwait(false);
                reconnect = true;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { reason = ex.Message; }
        if (!stop.IsCancellationRequested) Disconnected?.Invoke(reason ?? "EA's presence service closed the connection.");
    }

    private async Task<string?> ResubscribeAsync(Task reading, CancellationToken stop)
    {
        await Task.WhenAny(reading, Task.Delay(StreamSettle, stop)).ConfigureAwait(false);
        if (reading.IsCompleted) return null;
        try
        {
            if (_friends) await SubscribeToFriendsAsync(stop).ConfigureAwait(false);
            string[] players;
            lock (_players) players = _players.ToArray();
            foreach (var pd in players) await SubscribeToPlayerAsync(pd, stop).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (!stop.IsCancellationRequested && ex is PresenceException or HttpRequestException or IOException or OperationCanceledException)
        {
            return ex.Message;
        }
    }

    private static async Task<(int Status, string? Message)> AbandonAsync(
        Task<(int Status, string? Message)> reading, CancellationTokenSource streamStop, string reason)
    {
        await streamStop.CancelAsync().ConfigureAwait(false);
        try { await reading.ConfigureAwait(false); }
        catch (Exception ex) when (ex is OperationCanceledException or PresenceException or HttpRequestException or IOException) { }
        return (-1, reason);
    }

    private async Task<(int Status, string? Message)> ReadStreamAsync(byte[] token, CancellationToken stop)
    {
        using var request = await RequestAsync("ConnectToPresenceSession", PresenceMessages.WithPresence(token, _presence), stop).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) return (-1, $"EA's presence service answered HTTP {(int)response.StatusCode}.");
        var stream = await response.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
        try
        {
            while (await ReadFrameAsync(stream, stop).ConfigureAwait(false) is { } frame)
            {
                if (ReadNotice(frame) is not { } notice) continue;
                LastReceived = DateTimeOffset.UtcNow;
                await LookUpGameAsync(notice.Session, stop).ConfigureAwait(false);
                PresenceReceived?.Invoke(_tracker.Apply(notice, DateTimeOffset.UtcNow));
            }
        }
        catch (IOException ex) { return (-1, ex.Message); }
        catch (HttpRequestException ex) { return (-1, ex.Message); }
        return Status(response);
    }

    private PresenceNotice? ReadNotice(byte[] frame)
    {
        try { return PresenceMessages.ReadNotice(frame); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            NoticeSkipped?.Invoke($"Skipped a presence message Snow couldn't read: {ex.Message}");
            return null;
        }
    }

    private async Task LookUpGameAsync(PresenceSessionState? session, CancellationToken stop)
    {
        if (session is not { Online: true, ClientId: { Length: > 0 } clientId } || string.Equals(session.Network, "EA", StringComparison.OrdinalIgnoreCase)) return;
        var names = GameClientNames.Shared;
        if (names.Knows(clientId) || EaBlock.Until is not null || !_lookedUp.Add(clientId)) return;
        try
        {
            var response = await CallAsync(GetProductMethod, PresenceMessages.GetProduct(clientId, Locale()), stop).ConfigureAwait(false);
            if (PresenceMessages.ReadProductName(response) is { } name) names.Store(clientId, name);
        }
        catch (PresenceException) { }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
    }

    private async Task<byte[]> CallAsync(string method, byte[] body, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        timeout.CancelAfter(CallTimeout);
        using var request = await RequestAsync(method, body, timeout.Token).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new PresenceException($"EA's presence service answered HTTP {(int)response.StatusCode} to {method}.");
        var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var frame = await ReadFrameAsync(stream, timeout.Token).ConfigureAwait(false);
        while (await ReadFrameAsync(stream, timeout.Token).ConfigureAwait(false) is not null) { }
        var (status, message) = Status(response);
        if (status != 0) throw new PresenceException($"{method} failed: {message ?? $"gRPC status {status}"}", status);
        return frame ?? [];
    }

    private async Task<HttpRequestMessage> RequestAsync(string method, byte[] body, CancellationToken cancellationToken)
    {
        var accessToken = await _accessToken(cancellationToken).ConfigureAwait(false) ?? throw new PresenceException("Not signed in.");
        var frame = new byte[5 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1), body.Length);
        body.CopyTo(frame, 5);
        var request = new HttpRequestMessage(HttpMethod.Post, Host + (method.StartsWith('/') ? method : Service + method))
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent(frame),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        request.Headers.TryAddWithoutValidation("te", "trailers");
        request.Headers.TryAddWithoutValidation("authorization", "Bearer " + accessToken);
        request.Headers.TryAddWithoutValidation("X-Call-Sequence", Interlocked.Increment(ref _sequence).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return request;
    }

    internal static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[5];
        var read = 0;
        while (read < header.Length)
        {
            var n = await stream.ReadAsync(header.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0) return null;
                throw new IOException("EA's presence service cut a message short.");
            }
            read += n;
        }
        if (header[0] != 0) throw new IOException("EA's presence service sent a compressed message.");
        var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
        if (length is < 0 or > 4 * 1024 * 1024) throw new IOException($"Bad presence message length {length}.");
        var message = new byte[length];
        await stream.ReadExactlyAsync(message, cancellationToken).ConfigureAwait(false);
        return message;
    }

    private static (int Status, string? Message) Status(HttpResponseMessage response)
    {
        string? Header(string name) =>
            response.TrailingHeaders.TryGetValues(name, out var t) ? t.FirstOrDefault()
            : response.Headers.TryGetValues(name, out var h) ? h.FirstOrDefault() : null;
        var status = int.TryParse(Header("grpc-status"), out var s) ? s : -1;
        var message = Header("grpc-message") is { Length: > 0 } m ? Uri.UnescapeDataString(m) : null;
        return (status, status == 0 ? null : message ?? $"gRPC status {status}");
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_stream is not null) { try { await _stream.ConfigureAwait(false); } catch (Exception) { } }
        if (_session is { } session)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                using var request = await RequestAsync("DeletePresenceSession", PresenceMessages.WithToken(session.Token), timeout.Token).ConfigureAwait(false);
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception) { }
        }
        _http.Dispose();
        _stop.Dispose();
    }
}
