using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snow.Core.Platform;

public sealed class DiscordIpc : IDisposable
{
    private const int OpHandshake = 0, OpFrame = 1, OpClose = 2;
    private static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(5);

    private readonly Stream _stream;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _waiting = new();
    private int _nonce;
    private int _closed;

    public string ClientId { get; }

    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    public event Action<string, JsonNode?>? Event;

    private DiscordIpc(Stream stream, string clientId)
    {
        _stream = stream;
        ClientId = clientId;
    }

    public static async Task<DiscordIpc?> ConnectAsync(string clientId, CancellationToken cancellationToken = default)
    {
        foreach (var open in Endpoints())
        {
            Stream? stream = null;
            try
            {
                stream = await open(cancellationToken).ConfigureAwait(false);
                if (stream is null) continue;
                var ipc = new DiscordIpc(stream, clientId);
                await ipc.WriteAsync(OpHandshake, new JsonObject { ["v"] = 1, ["client_id"] = clientId }, cancellationToken).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(ReplyWait);
                var (op, reply) = await ipc.ReadAsync(timeout.Token).ConfigureAwait(false);
                if (op == OpFrame && reply?["evt"]?.GetValue<string>() == "READY")
                {
                    _ = ipc.ReadLoopAsync();
                    return ipc;
                }
                ipc.Dispose();
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or JsonException or TimeoutException or UnauthorizedAccessException)
            {
                stream?.Dispose();
                if (cancellationToken.IsCancellationRequested) throw;
            }
        }
        return null;
    }

    public async Task SetActivityAsync(JsonObject? activity, int? pid = null, CancellationToken cancellationToken = default) =>
        await CommandAsync("SET_ACTIVITY", new JsonObject { ["pid"] = pid ?? Environment.ProcessId, ["activity"] = activity }, null, "Discord refused the status",
            cancellationToken).ConfigureAwait(false);

    public async Task SubscribeAsync(string evt, CancellationToken cancellationToken = default) =>
        await CommandAsync("SUBSCRIBE", null, evt, $"Discord refused {evt}", cancellationToken).ConfigureAwait(false);

    public async Task AcceptJoinRequestAsync(string userId, CancellationToken cancellationToken = default) =>
        await CommandAsync("SEND_ACTIVITY_JOIN_INVITE", new JsonObject { ["user_id"] = userId }, null, "Discord refused the join request",
            cancellationToken).ConfigureAwait(false);

    private async Task CommandAsync(string cmd, JsonObject? args, string? evt, string refused, CancellationToken cancellationToken)
    {
        if (IsClosed) throw new IOException("Discord closed the connection");
        var nonce = Interlocked.Increment(ref _nonce).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var reply = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[nonce] = reply;
        try
        {
            var body = new JsonObject { ["cmd"] = cmd, ["nonce"] = nonce };
            if (args is not null) body["args"] = args;
            if (evt is not null) body["evt"] = evt;
            await WriteAsync(OpFrame, body, cancellationToken).ConfigureAwait(false);
            var answer = await reply.Task.WaitAsync(ReplyWait, cancellationToken).ConfigureAwait(false);
            if (answer?["evt"]?.GetValue<string>() == "ERROR") throw new InvalidOperationException(answer["data"]?["message"]?.GetValue<string>() ?? refused);
        }
        catch (TimeoutException) { throw new IOException("Discord didn't answer"); }
        finally { _waiting.TryRemove(nonce, out _); }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var (op, body) = await ReadAsync(CancellationToken.None).ConfigureAwait(false);
                if (op == OpClose) break;
                if (op != OpFrame || body is null) continue;
                if (body["nonce"]?.GetValue<string>() is { } nonce && _waiting.TryRemove(nonce, out var waiting))
                    waiting.TrySetResult(body);
                else if (body["cmd"]?.GetValue<string>() == "DISPATCH" && body["evt"]?.GetValue<string>() is { } evt)
                    Event?.Invoke(evt, body["data"]);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or JsonException or InvalidOperationException or OperationCanceledException) { }
        finally
        {
            Interlocked.Exchange(ref _closed, 1);
            foreach (var waiting in _waiting.Values) waiting.TrySetException(new IOException("Discord closed the connection"));
        }
    }

    private async Task WriteAsync(int op, JsonObject payload, CancellationToken cancellationToken)
    {
        var json = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var frame = new byte[8 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), json.Length);
        json.CopyTo(frame, 8);
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _writing.Release(); }
    }

    private async Task<(int Op, JsonNode? Body)> ReadAsync(CancellationToken cancellationToken)
    {
        var header = new byte[8];
        await _stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var op = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 1 << 20) throw new IOException("bad frame from Discord");
        var body = new byte[length];
        await _stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return (op, length == 0 ? null : JsonNode.Parse(body));
    }

    private static IEnumerable<Func<CancellationToken, Task<Stream?>>> Endpoints()
    {
        if (OperatingSystem.IsWindows())
        {
            for (var i = 0; i < 10; i++)
            {
                var name = $"discord-ipc-{i}";
                yield return async ct =>
                {
                    var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                    try { await pipe.ConnectAsync(200, ct).ConfigureAwait(false); return pipe; }
                    catch (TimeoutException) { await pipe.DisposeAsync().ConfigureAwait(false); return null; }
                };
            }
            yield break;
        }
        foreach (var path in SocketPaths())
        {
            if (!File.Exists(path)) continue;
            yield return async ct =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException) { socket.Dispose(); return null; }
            };
        }
    }

    public static IEnumerable<string> SocketPaths()
    {
        var roots = new List<string>();
        foreach (var variable in new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" })
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } dir && !roots.Contains(dir)) roots.Add(dir);
        if (!roots.Contains("/tmp")) roots.Add("/tmp");
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        var folders = new List<string>(roots);
        if (runtime is { Length: > 0 })
            foreach (var app in new[] { "com.discordapp.Discord", "com.discordapp.DiscordCanary", "dev.vencord.Vesktop", "xyz.armcord.ArmCord" })
            {
                folders.Add(Path.Combine(runtime, "app", app));
                folders.Add(Path.Combine(runtime, ".flatpak", app, "xdg-run"));
            }
        if (runtime is { Length: > 0 }) folders.Add(Path.Combine(runtime, "snap.discord"));
        foreach (var folder in folders)
            for (var i = 0; i < 10; i++) yield return Path.Combine(folder, $"discord-ipc-{i}");
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _closed, 1);
        _stream.Dispose();
        _writing.Dispose();
    }
}
