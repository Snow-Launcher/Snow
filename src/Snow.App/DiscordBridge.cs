using System.Diagnostics;
using Snow.Core.Platform;

namespace Snow.App;

public static class DiscordBridge
{
    private static readonly object Gate = new();
    private static Process? _running;
    private static System.Net.Sockets.TcpListener? _listener;
    private static string _key = "";

    public static bool IsRunning
    {
        get
        {
            lock (Gate)
            {
                try { return _running is { HasExited: false }; }
                catch (InvalidOperationException) { return false; }
            }
        }
    }

    public static bool Start(IReporter reporter)
    {
        if (!Wine.IsNeeded) return false;
        lock (Gate)
        {
            try
            {
                if (_running is { HasExited: false }) return true;
                if (!DiscordIpc.SocketPaths().Any(File.Exists)) return false;
                if (Extract() is not { } exe) return false;
                StopStale();
                var port = Listen(reporter);
                var start = Wine.StartInfo(exe, $"{port} {_key}", Path.GetDirectoryName(exe)!);
                start.Environment["WINEDEBUG"] = "-all";
                if (Wine.Config.Runner == WineRunner.Umu) start.Environment["PROTON_VERB"] = "runinprefix";
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                _running = Process.Start(start);
                if (_running is null) return false;
                _running.OutputDataReceived += (_, _) => { };
                _running.ErrorDataReceived += (_, e) => { if (HelperOutput.IsOwn(e.Data)) reporter.Warn(e.Data!); };
                _running.BeginOutputReadLine();
                _running.BeginErrorReadLine();
                return true;
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                reporter.Warn($"Discord bridge: {ex.Message}");
                return false;
            }
        }
    }

    private static void StopStale()
    {
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (!process.ProcessName.StartsWith("snow-discord-br", StringComparison.OrdinalIgnoreCase)) continue;
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
    }

    private static int Listen(IReporter reporter)
    {
        if (_listener is not null) return ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
        _key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        _listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        _listener.Start();
        var listener = _listener;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                System.Net.Sockets.TcpClient client;
                try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ObjectDisposedException) { return; }
                _ = ServeAsync(client, reporter);
            }
        });
        return ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
    }

    private static async Task ServeAsync(System.Net.Sockets.TcpClient client, IReporter reporter)
    {
        using (client)
        {
            try
            {
                var game = client.GetStream();
                var line = new List<byte>();
                var one = new byte[1];
                using (var keyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                    while (line.Count <= 64)
                    {
                        if (await game.ReadAsync(one, keyTimeout.Token).ConfigureAwait(false) == 0) return;
                        if (one[0] == (byte)'\n') break;
                        line.Add(one[0]);
                    }
                if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(line.ToArray(), System.Text.Encoding.ASCII.GetBytes(_key))) return;

                if (DiscordIpc.SocketPaths().FirstOrDefault(File.Exists) is not { } path) return;
                using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
                await socket.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(path)).ConfigureAwait(false);
                using var discord = new System.Net.Sockets.NetworkStream(socket, ownsSocket: false);
                await Task.WhenAny(PumpAsync(game, discord, "game -> discord"), PumpAsync(discord, game, "discord -> game")).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException)
            {
                reporter.Warn($"Discord bridge: {ex.Message}");
            }
        }
    }

    private static readonly bool Trace = Environment.GetEnvironmentVariable("SNOW_DISCORD_TRACE") == "1";

    private static async Task PumpAsync(Stream from, Stream to, string direction)
    {
        var buffer = new byte[65536];
        int read;
        while ((read = await from.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            if (Trace)
            {
                var text = new string(System.Text.Encoding.UTF8.GetString(buffer, 0, read).Select(c => char.IsControl(c) ? '.' : c).ToArray());
                Console.Error.WriteLine($"[discord {DateTime.Now:HH:mm:ss}] {direction}: {(text.Length > 1500 ? text[..1500] + "…" : text)}");
            }
        }
    }

    private static string? Extract()
    {
        using var embedded = typeof(DiscordBridge).Assembly.GetManifestResourceStream("Snow.App.snow-discord-bridge.exe");
        if (embedded is null) return null;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "bin", "snow-discord-bridge.exe");
        using var copy = new MemoryStream();
        embedded.CopyTo(copy);
        var bytes = copy.ToArray();
        if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        return file;
    }
}
