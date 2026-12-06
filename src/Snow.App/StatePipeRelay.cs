using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class StatePipeRelay(WineConfig wine, IReporter reporter) : IStatePipeRelay
{
    private const string ResourceName = "Snow.App.snow-state-pipe-relay.exe";

    public static StatePipeRelay? For(string gameId, IReporter reporter)
    {
        if (!Wine.IsNeeded) return null;
        using (Wine.ForGame(gameId)) return new StatePipeRelay(Wine.Config, reporter);
    }

    public async Task<Stream?> ConnectAsync(string pipeName, CancellationToken cancellationToken)
    {
        if (Extract() is not { } exe) return null;
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Process? relay = null;
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            ProcessStartInfo start;
            using (Wine.Use(wine)) start = Wine.StartInfo(exe, [pipeName, port.ToString(System.Globalization.CultureInfo.InvariantCulture), key], Path.GetDirectoryName(exe)!);
            start.Environment["WINEDEBUG"] = "-all";
            if (wine.Runner == WineRunner.Umu) start.Environment["PROTON_VERB"] = "runinprefix";
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            relay = Process.Start(start);
            if (relay is null) return null;
            relay.OutputDataReceived += (_, _) => { };
            relay.ErrorDataReceived += (_, e) => { if (HelperOutput.IsOwn(e.Data)) reporter.Warn(e.Data!); };
            relay.BeginOutputReadLine();
            relay.BeginErrorReadLine();

            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                if (await KeyMatchesAsync(client, key, cancellationToken).ConfigureAwait(false))
                {
                    relay.Dispose();
                    relay = null;
                    return client.GetStream();
                }
                client.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            reporter.Warn($"Game state relay: {ex.Message}");
            return null;
        }
        finally
        {
            listener.Stop();
            if (relay is not null)
            {
                try { if (!relay.HasExited) relay.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                relay.Dispose();
                EndRelaysWith(key);
            }
        }
    }

    private static void EndRelaysWith(string key)
    {
        if (!OperatingSystem.IsLinux()) return;
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid)) continue;
            try
            {
                if (!File.ReadAllText(Path.Combine(dir, "cmdline")).Contains(key, StringComparison.Ordinal)) continue;
                using var process = Process.GetProcessById(pid);
                process.Kill();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static async Task<bool> KeyMatchesAsync(TcpClient client, string key, CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        var line = new List<byte>();
        var one = new byte[1];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (line.Count <= 64)
            {
                if (await stream.ReadAsync(one, timeout.Token).ConfigureAwait(false) == 0) return false;
                if (one[0] == (byte)'\n') break;
                line.Add(one[0]);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
        return CryptographicOperations.FixedTimeEquals(line.ToArray(), Encoding.ASCII.GetBytes(key));
    }

    private static string? Extract()
    {
        using var embedded = typeof(StatePipeRelay).Assembly.GetManifestResourceStream(ResourceName);
        if (embedded is null) return null;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "bin", "snow-state-pipe-relay.exe");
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
