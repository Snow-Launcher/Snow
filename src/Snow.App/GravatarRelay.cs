using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Snow.App;

public sealed class GravatarRelay : IDisposable
{
    private const string Upstream = "https://secure.gravatar.com";
    private const int CacheLimit = 400;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly IReporter _reporter;
    private readonly bool _verbose;
    private readonly ConcurrentDictionary<string, (byte[] Body, string Type)> _cache = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;

    public GravatarRelay(IReporter reporter, bool verbose = false)
    {
        _reporter = reporter;
        _verbose = verbose;
    }

    public bool Start()
    {
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, 80);
            _listener.Start();
        }
        catch (SocketException ex)
        {
            _listener = null;
            _reporter.Warn($"Gravatar relay: port 80 not available ({ex.SocketErrorCode}). " +
                           (OperatingSystem.IsLinux() ? "Run: snow gravatar on" : "Is another program using port 80?"));
            return false;
        }
        _stop = new CancellationTokenSource();
        _ = AcceptAsync(_listener, _stop.Token);
        _reporter.Info("Gravatar relay on 127.0.0.1:80 (BF4's Battlelog pictures).");
        return true;
    }

    private async Task AcceptAsync(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false); }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = ServeAsync(client, stop);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var stream = client.GetStream();
                var target = await ReadRequestTargetAsync(stream, timeout.Token).ConfigureAwait(false);
                if (target is null) return;
                var (status, type, body) = await AnswerAsync(target, timeout.Token).ConfigureAwait(false);
                if (_verbose) _reporter.Info($"[gravatar] {target} -> {status}");
                var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                           "Cache-Control: max-age=86400\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
        }
    }

    internal static async Task<string?> ReadRequestTargetAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
            if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }
        var line = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n", 2)[0].Split(' ');
        return line.Length >= 2 && line[0] is "GET" or "HEAD" && line[1].StartsWith('/') ? line[1] : null;
    }

    private async Task<(string Status, string Type, byte[] Body)> AnswerAsync(string target, CancellationToken cancellationToken)
    {
        if (!IsAvatarPath(target)) return ("404 Not Found", "text/plain", "Snow relays only Gravatar avatars."u8.ToArray());
        if (_cache.TryGetValue(target, out var hit)) return ("200 OK", hit.Type, hit.Body);
        try
        {
            var response = await Http.GetAsync(Upstream + target, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location &&
                UpgradedRedirect(location) is { } next)
            {
                response.Dispose();
                response = await Http.GetAsync(next, cancellationToken).ConfigureAwait(false);
            }
            using var _ = response;
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var type = response.Content.Headers.ContentType?.ToString() ?? "image/png";
            if (!response.IsSuccessStatusCode) return ($"{(int)response.StatusCode} {response.ReasonPhrase}", type, body);
            if (_cache.Count < CacheLimit) _cache[target] = (body, type);
            return ("200 OK", type, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ("502 Bad Gateway", "text/plain", Encoding.UTF8.GetBytes(ex.Message));
        }
    }

    internal static Uri? UpgradedRedirect(Uri location)
    {
        var absolute = location.IsAbsoluteUri ? location : new Uri(new Uri(Upstream), location);
        if (absolute.Scheme is not ("http" or "https")) return null;
        return new UriBuilder(absolute) { Scheme = "https", Port = -1 }.Uri;
    }

    private static readonly System.Buffers.SearchValues<char> HashEnd = System.Buffers.SearchValues.Create("?.");

    internal static bool IsAvatarPath(string target)
    {
        if (!target.StartsWith("/avatar/", StringComparison.Ordinal)) return false;
        var rest = target["/avatar/".Length..];
        var end = rest.IndexOfAny(HashEnd);
        var hash = end < 0 ? rest : rest[..end];
        return hash.Length is 32 or 64 && hash.All(Uri.IsHexDigit) && !target.Contains("..", StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _listener?.Stop();
        _stop?.Dispose();
    }
}

public static class GravatarSetup
{
    private const string Marker = "# snow: gravatar relay for BF4";
    private const string Entry = "127.0.0.1 www.gravatar.com " + Marker;
    private const string SysctlFile = "/etc/sysctl.d/60-snow-gravatar.conf";
    private const string PortSetting = "/proc/sys/net/ipv4/ip_unprivileged_port_start";

    public static string HostsPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")
        : "/etc/hosts";

    public static bool HostsReady => File.Exists(HostsPath) && File.ReadAllText(HostsPath).Contains(Marker, StringComparison.Ordinal);

    public static bool PortReady => !OperatingSystem.IsLinux() || IsRoot ||
        (File.Exists(PortSetting) && int.TryParse(File.ReadAllText(PortSetting).Trim(), out var start) && start <= 80);

    public static bool Ready => HostsReady && PortReady;

    public static bool IsRoot => !OperatingSystem.IsWindows() && Environment.UserName == "root";

    public static IReadOnlyList<string> Apply()
    {
        var done = new List<string>();
        if (!HostsReady)
        {
            var text = File.ReadAllText(HostsPath);
            File.AppendAllText(HostsPath, (text.EndsWith('\n') ? "" : Environment.NewLine) + Entry + Environment.NewLine);
            done.Add($"{HostsPath}: www.gravatar.com -> 127.0.0.1");
        }
        if (OperatingSystem.IsLinux() && !File.Exists(SysctlFile))
        {
            File.WriteAllText(SysctlFile, "# Snow's Gravatar relay for BF4 listens on port 80 (snow gravatar off removes this)\n" +
                                          "net.ipv4.ip_unprivileged_port_start=80\n");
            File.WriteAllText(PortSetting, "80");
            done.Add($"{SysctlFile}: ports from 80 up usable without root");
        }
        return done;
    }

    public static IReadOnlyList<string> Remove()
    {
        var done = new List<string>();
        if (HostsReady)
        {
            var kept = File.ReadAllLines(HostsPath).Where(l => !l.Contains(Marker, StringComparison.Ordinal));
            File.WriteAllLines(HostsPath, kept);
            done.Add($"{HostsPath}: entry removed");
        }
        if (OperatingSystem.IsLinux() && File.Exists(SysctlFile))
        {
            File.Delete(SysctlFile);
            File.WriteAllText(PortSetting, "1024");
            done.Add($"{SysctlFile} removed; ports below 1024 need root again");
        }
        return done;
    }
}
