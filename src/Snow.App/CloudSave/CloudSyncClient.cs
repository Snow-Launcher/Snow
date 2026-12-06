#pragma warning disable CA5351
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Snow.Core.Game;

namespace Snow.App;

internal sealed record CloudSyncTarget(string Url, IReadOnlyDictionary<string, string> Headers);

internal sealed class CloudSyncLock(HttpClient http, string pid, string token, string lockId, IReadOnlyList<CloudSaveFile> files) : IAsyncDisposable
{
    public string Pid => pid;
    public string Token => token;
    public string LockId => lockId;
    public IReadOnlyList<CloudSaveFile> Files => files;

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{CloudSyncClient.Api}/lock/delete/{pid}");
            request.Headers.Add("X-Origin-AuthToken", token);
            request.Headers.Add("X-Origin-Sync-Lock", lockId);
            request.Content = new ByteArrayContent(Array.Empty<byte>());
            using var _ = await http.SendAsync(request).ConfigureAwait(false);
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) { }
    }
}

internal sealed class CloudSyncClient(SnowSession session)
{
    internal const string Api = "https://cloudsync.juno.ea.com";

    private static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromMinutes(2),
    };

    private string? _pid;

    private static readonly TimeSpan[] LockedRetries = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6)];

    public async Task<CloudSyncLock> LockAsync(string syncId, bool write, CancellationToken cancellationToken)
    {
        foreach (var wait in LockedRetries)
        {
            try { return await TryLockAsync(syncId, write, cancellationToken).ConfigureAwait(false); }
            catch (CloudSyncLockedException) { await Task.Delay(wait, cancellationToken).ConfigureAwait(false); }
        }
        return await TryLockAsync(syncId, write, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CloudSyncLock> TryLockAsync(string syncId, bool write, CancellationToken cancellationToken)
    {
        var token = await session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("not signed in");
        var pid = _pid ??= await UserIdAsync(token, cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api}/lock/{(write ? "write" : "read")}/{pid}/{syncId}");
        request.Headers.Add("X-Origin-AuthToken", token);
        request.Content = new ByteArrayContent(Array.Empty<byte>());
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var lockId = response.Headers.TryGetValues("X-Origin-Sync-Lock", out var values) ? values.FirstOrDefault() : null;
        if (lockId is null)
            throw response.StatusCode == HttpStatusCode.Conflict
                ? new CloudSyncLockedException()
                : new InvalidOperationException($"EA's cloud sync said {(int)response.StatusCode}");
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var files = new List<CloudSaveFile>();
        try
        {
            if (XDocument.Parse(body).Descendants().FirstOrDefault(e => e.Name.LocalName == "manifest")?.Value is { Length: > 0 } manifestUrl)
            {
                using var manifest = await Http.GetAsync(manifestUrl, cancellationToken).ConfigureAwait(false);
                if (manifest.IsSuccessStatusCode) files = CloudSaveManifest.Parse(await manifest.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            }
        }
        catch (System.Xml.XmlException) { }
        return new CloudSyncLock(Http, pid, token, lockId, files);
    }

    public static async Task<Dictionary<string, CloudSyncTarget>> AuthorizeAsync(CloudSyncLock sync,
        IReadOnlyList<(string Verb, string Resource, string? Md5, string? ContentType)> requests, CancellationToken cancellationToken)
    {
        var xml = new XElement("requests", requests.Select((r, i) => new XElement("request", new XAttribute("id", i),
            new XElement("verb", r.Verb), new XElement("resource", r.Resource),
            r.Md5 is null ? null : new XElement("md5", r.Md5),
            r.ContentType is null ? null : new XElement("content-type", r.ContentType))));
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{Api}/lock/authorize/{sync.Pid}");
        request.Headers.Add("X-Origin-AuthToken", sync.Token);
        request.Headers.Add("X-Origin-Sync-Lock", sync.LockId);
        request.Content = new StringContent(xml.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var targets = new Dictionary<string, CloudSyncTarget>();
        foreach (var r in XDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))
                     .Descendants().Where(e => e.Name.LocalName == "request"))
        {
            if ((string?)r.Attribute("id") is not { } id || r.Elements().FirstOrDefault(e => e.Name.LocalName == "url")?.Value is not { Length: > 0 } url) continue;
            var headers = r.Descendants().Where(e => e.Name.LocalName == "header" && e.Attribute("key") is not null)
                .ToDictionary(e => (string)e.Attribute("key")!, e => (string?)e.Attribute("value") ?? "", StringComparer.OrdinalIgnoreCase);
            targets[id] = new CloudSyncTarget(url, headers);
        }
        return targets;
    }

    public static async Task<byte[]?> DownloadAsync(string url, string md5, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return await IntactAsync(bytes, md5, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<byte[]?> IntactAsync(byte[] bytes, string md5, CancellationToken cancellationToken)
    {
        if (Convert.ToBase64String(MD5.HashData(bytes)) == md5) return bytes;
        if (bytes is [0x1f, 0x8b, ..])
        {
            try
            {
                using var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
                using var plain = new MemoryStream();
                await gzip.CopyToAsync(plain, cancellationToken).ConfigureAwait(false);
                var unpacked = plain.ToArray();
                if (Convert.ToBase64String(MD5.HashData(unpacked)) == md5) return unpacked;
            }
            catch (InvalidDataException) { }
        }
        return null;
    }

    public static async Task<bool> UploadAsync(CloudSyncTarget target, byte[] body, string? md5, string? contentType, bool gzip, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, target.Url) { Content = new ByteArrayContent(body) };
        if (gzip && !target.Headers.ContainsKey("Content-Encoding")) request.Content.Headers.ContentEncoding.Add("gzip");
        foreach (var (key, value) in target.Headers)
            if (!request.Headers.TryAddWithoutValidation(key, value)) request.Content.Headers.TryAddWithoutValidation(key, value);
        if (md5 is not null && !target.Headers.ContainsKey("Content-MD5")) request.Content.Headers.TryAddWithoutValidation("Content-MD5", md5);
        if (contentType is not null && !target.Headers.ContainsKey("Content-Type")) request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && Environment.GetEnvironmentVariable("SNOW_VERBOSE") is not null)
            Console.Error.WriteLine($"upload: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)}");
        return response.IsSuccessStatusCode;
    }

    public static byte[] Gzip(byte[] bytes)
    {
        using var packed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(bytes);
        return packed.ToArray();
    }

    private static async Task<string> UserIdAsync(string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://gateway.ea.com/proxy/identity/pids/me");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var id = doc.RootElement.GetProperty("pid").GetProperty("pidId");
        return id.ValueKind == JsonValueKind.Number ? id.GetRawText() : id.GetString() ?? throw new InvalidOperationException("no user id");
    }
}

internal sealed class CloudSyncLockedException : InvalidOperationException
{
    public CloudSyncLockedException() : base("another machine is syncing this game right now") { }
    public CloudSyncLockedException(string message) : base(message) { }
    public CloudSyncLockedException(string message, Exception inner) : base(message, inner) { }
}
