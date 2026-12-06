using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Snow.Core.Battlelog;

public sealed class BeaconPush : IAsyncDisposable
{
    public sealed record Credentials(string Address, string Operator, string User, string Token);

    public sealed record Frame(char Kind, IReadOnlyList<(string Type, JsonElement Data)> Messages, string? CloseReason = null);

    private readonly ClientWebSocket _socket = new();
    private readonly TaskCompletionSource<string?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stop = new();
    private Task? _reader;

    public Task<string?> Closed => _closed.Task;

    public static Credentials? ReadCredentials(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(json.AsMemory(start));
            if (!doc.RootElement.TryGetProperty("globalContext", out var global) ||
                !global.TryGetProperty("pushConnections", out var connections) || connections.ValueKind != JsonValueKind.Array ||
                connections.GetArrayLength() == 0) return null;
            var push = connections[0];
            string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var address = Str(push, "sslWsAddress") ?? Str(push, "wsAddress");
            var op = Str(global, "pushOperator") ?? Str(push, "apiKey");
            var user = Str(push, "user");
            var token = Str(push, "token");
            return address is { Length: > 0 } && op is { Length: > 0 } && user is { Length: > 0 } && token is { Length: > 0 }
                ? new Credentials(address, op, user, token) : null;
        }
        catch (JsonException) { return null; }
    }

    public static Frame? Decode(string frame)
    {
        if (frame.Length == 0) return null;
        var kind = frame[0];
        if (kind is 'o' or 'h') return new Frame(kind, []);
        try
        {
            using var doc = JsonDocument.Parse(frame.AsMemory(1));
            if (kind == 'c')
            {
                var parts = doc.RootElement.EnumerateArray().Select(e => e.ToString()).ToList();
                return new Frame(kind, [], string.Join(" ", parts));
            }
            if (kind != 'a') return null;
            var messages = new List<(string, JsonElement)>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                using var inner = JsonDocument.Parse(item.GetString()!);
                if (inner.RootElement.ValueKind != JsonValueKind.Array || inner.RootElement.GetArrayLength() < 1) continue;
                var type = inner.RootElement[0].GetString() ?? "";
                var data = inner.RootElement.GetArrayLength() > 1 ? inner.RootElement[1].Clone() : default;
                messages.Add((type, data));
            }
            return new Frame(kind, messages);
        }
        catch (JsonException) { return null; }
    }

    public static string Encode(string type, object data) =>
        JsonSerializer.Serialize(new[] { JsonSerializer.Serialize(new object[] { type, data }) });

    public async Task ConnectAsync(Credentials credentials, IReadOnlyList<string> channels, CancellationToken cancellationToken)
    {
        var session = Guid.NewGuid().ToString("N")[..8];
        var server = Random.Shared.Next(100, 1000);
        var uri = new Uri($"wss://{credentials.Address}/session/{server}/{session}/websocket");
        _socket.Options.SetRequestHeader("Origin", BattlelogSession.Host);
        _socket.Options.SetRequestHeader("User-Agent", "Mozilla/5.0");
        await _socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);

        await ExpectAsync(f => f.Kind == 'o', "the connection to open", cancellationToken).ConfigureAwait(false);
        await SendAsync(Encode("handshake-request", new { operatorId = credentials.Operator, userId = credentials.User, token = credentials.Token, clientVersion = "1" }),
            cancellationToken).ConfigureAwait(false);
        var accepted = await ExpectAsync(f => f.Messages.Any(m => m.Type is "handshake-accept" or "handshake-reject" or "error-message"),
            "the handshake", cancellationToken).ConfigureAwait(false);
        if (accepted.Messages.Any(m => m.Type != "handshake-accept"))
            throw new InvalidOperationException($"Battlelog refused the connection ({accepted.Messages[0].Type}).");
        await SendAsync(Encode("set-subscriptions-request", new { subscriptions = channels }), cancellationToken).ConfigureAwait(false);
        await ExpectAsync(f => f.Messages.Any(m => m.Type == "subscriptions-changed"), "the subscription", cancellationToken).ConfigureAwait(false);
        _reader = Task.Run(ReadLoopAsync, CancellationToken.None);
    }

    private async Task<Frame> ExpectAsync(Func<Frame, bool> wanted, string what, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            while (true)
            {
                var text = await ReceiveAsync(timeout.Token).ConfigureAwait(false)
                           ?? throw new InvalidOperationException($"Battlelog closed the connection before {what}.");
                if (Decode(text) is not { } frame) continue;
                if (frame.Kind == 'c') throw new InvalidOperationException($"Battlelog closed the connection before {what} ({frame.CloseReason}).");
                if (wanted(frame)) return frame;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Battlelog didn't answer {what}.");
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var text = await ReceiveAsync(_stop.Token).ConfigureAwait(false);
                if (text is null) { _closed.TrySetResult(null); return; }
                if (Decode(text) is { Kind: 'c' } frame) { _closed.TrySetResult(frame.CloseReason); return; }
            }
        }
        catch (OperationCanceledException) { _closed.TrySetResult(null); }
        catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException) { _closed.TrySetResult(ex.Message); }
    }

    private async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var text = new MemoryStream();
        while (true)
        {
            var result = await _socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            text.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
        }
    }

    private Task SendAsync(string text, CancellationToken cancellationToken) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                if (_reader is null) await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
                else
                {
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
                    await _closed.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or InvalidOperationException) { }
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_reader is not null) { try { await _reader.ConfigureAwait(false); } catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { } }
        _socket.Dispose();
        _stop.Dispose();
    }
}
