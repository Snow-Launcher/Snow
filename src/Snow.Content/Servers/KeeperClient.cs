using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snow.Content.Servers;

public sealed class KeeperClient
{
    private const string Api = "https://keeper.battlelog.com/snapshot/";

    private static readonly Lazy<HttpClient> Shared = new(() =>
    {
        var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Snow/1.0 (+https://github.com/Snow-Launcher/Snow)");
        return http;
    });

    private readonly HttpClient _http;

    public KeeperClient(HttpClient? http = null) => _http = http ?? Shared.Value;

    public async Task<JsonObject?> SnapshotAsync(string serverGuid, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(serverGuid, out var guid)) return null;
        try
        {
            var text = await _http.GetStringAsync(Api + guid.ToString("D"), cancellationToken).ConfigureAwait(false);
            return ReadSnapshot(text);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    internal static JsonObject? ReadSnapshot(string text)
    {
        try
        {
            return JsonNode.Parse(text) is JsonObject { } root && root["snapshot"] is JsonObject snapshot && (string?)snapshot["status"] == "SUCCESS"
                ? snapshot.DeepClone().AsObject()
                : null;
        }
        catch (JsonException) { return null; }
    }
}
