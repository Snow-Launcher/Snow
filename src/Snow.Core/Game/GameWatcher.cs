using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Snow.Core.Platform;

namespace Snow.Core.Game;

public sealed record GameEvent(DateTimeOffset At, string Kind, string Detail);

public sealed class GameWatcher
{
    private readonly string _pipeName;
    private readonly string _processName;
    private readonly string _displayName;
    private readonly IStatePipeRelay? _relay;

    public GameWatcher(string pipeName, string processName, string displayName, IStatePipeRelay? relay = null)
    {
        _pipeName = pipeName;
        _processName = processName;
        _displayName = displayName;
        _relay = relay;
    }

    public GameWatcher(GameProfile profile)
        : this(profile.PipeName, profile.ProcessName, profile.DisplayName) { }

    public event Action<GameEvent>? Event;

    public async Task<IReadOnlyList<GameEvent>> RunAsync(CancellationToken cancellationToken)
    {
        var events = new List<GameEvent>();
        void Emit(string kind, string detail)
        {
            var e = new GameEvent(DateTimeOffset.Now, kind, detail);
            events.Add(e);
            Event?.Invoke(e);
        }

        using var processGone = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pipeTask = ReadPipeAsync(Emit, processGone.Token, cancellationToken);

        var process = await WaitForProcessAsync(cancellationToken).ConfigureAwait(false);
        if (process is null)
        {
            Emit("watch", $"Stopped before {_displayName} started.");
            await processGone.CancelAsync().ConfigureAwait(false);
            await pipeTask.ConfigureAwait(false);
            return events;
        }
        Emit("process", $"{_displayName} running (pid {process.Id}).");

        try { await GameProcesses.WaitForExitAsync(process, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }

        int? exitCode = null;
        try { exitCode = process.HasExited ? process.ExitCode : null; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
        Emit("process", exitCode is null
            ? $"{_displayName} closed."
            : $"{_displayName} closed (exit code {exitCode}{(exitCode == 0 ? ", clean" : "")}).");

        await processGone.CancelAsync().ConfigureAwait(false);
        await pipeTask.ConfigureAwait(false);
        process.Dispose();
        return events;
    }

    private async Task<Process?> WaitForProcessAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var ps = GameProcesses.Find(_processName);
            foreach (var extra in ps.Skip(1)) extra.Dispose();
            var p = ps.FirstOrDefault();
            if (p is not null)
            {
                try { p.EnableRaisingEvents = true; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                return p;
            }
            try { await Task.Delay(250, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        return null;
    }

    private async Task ReadPipeAsync(Action<string, string> emit, CancellationToken processGone, CancellationToken cancellationToken)
    {
        if (Wine.IsNeeded && _relay is null)
        {
            emit("pipe", $"state pipe {_pipeName} isn't reachable from outside Wine; tracking the process only.");
            return;
        }

        var attachedOnce = false;
        var warnedCantAttach = false;
        while (!processGone.IsCancellationRequested)
        {
            try
            {
                using var stream = await OpenAsync(processGone).ConfigureAwait(false);
                if (stream is null)
                {
                    if (!attachedOnce && !warnedCantAttach && IsProcessAlive())
                    {
                        warnedCantAttach = true;
                        emit("pipe", $"{_processName} is running but its state pipe ({_pipeName}) isn't accepting connections yet; retrying.");
                    }
                    goto reconnect;
                }
                attachedOnce = true;
                emit("pipe", $"connected to {_pipeName}{(_relay is null ? "" : " through Wine")}");
                if (await ReadStatesAsync(stream, emit, cancellationToken).ConfigureAwait(false)) return;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException or UnauthorizedAccessException)
            {
                emit("pipe", "State pipe ended: " + ex.Message);
            }

        reconnect:
            if (processGone.IsCancellationRequested || (attachedOnce && !IsProcessAlive())) return;
            try { await Task.Delay(300, processGone).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<Stream?> OpenAsync(CancellationToken processGone)
    {
        if (Wine.IsNeeded)
        {
            while (!IsProcessAlive()) await Task.Delay(500, processGone).ConfigureAwait(false);
            return await _relay!.ConnectAsync(_pipeName, processGone).ConfigureAwait(false);
        }

        var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(5000, processGone).ConfigureAwait(false);
            return pipe;
        }
        catch (TimeoutException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    internal static async Task<bool> ReadStatesAsync(Stream stream, Action<string, string> emit, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var held = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            int read;
            try { read = await stream.ReadAsync(buffer.AsMemory(held), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return true; }
            if (read == 0) { emit("pipe", "read 0 (pipe instance closed)"); return false; }

            emit("raw", Convert.ToHexString(buffer, held, read));
            held += read;
            var used = 0;
            foreach (var (key, value, end) in ParseMessages(buffer, held))
            {
                if (key.Length > 0) emit("state", value.Length > 0 ? $"{key} : {value}" : key);
                used = end;
            }
            held -= used;
            if (held > 0) Buffer.BlockCopy(buffer, used, buffer, 0, held);
            if (held == buffer.Length) held = 0;
        }
        return true;
    }

    private bool IsProcessAlive() => GameProcesses.IsRunning(_processName);

    internal static IEnumerable<(string Key, string Value, int End)> ParseMessages(byte[] array, int length)
    {
        var offset = 0;
        while (offset + 6 <= length)
        {
            int keyLen = array[offset + 4];
            if (offset + 7 + keyLen > length) break;
            int valLen = array[offset + 5 + keyLen] | array[offset + 6 + keyLen] << 8;
            int total = 7 + keyLen + valLen;
            if (offset + total > length) break;

            var key = Encoding.ASCII.GetString(array, offset + 5, keyLen).TrimEnd('\0');
            var value = Encoding.ASCII.GetString(array, offset + 7 + keyLen, valLen).TrimEnd('\0');
            offset += total;
            yield return (key, value, offset);
        }
    }
}
