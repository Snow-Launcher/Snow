using System.Text.Json;

namespace Snow.Core.Battlelog;

public sealed class EaLocalClient : IDisposable
{
    private const string Helper = "http://127.0.0.1:3215";
    private const string Origin = "https://battlelog.battlefield.com";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<string> GetInstalledBaseGameOfferAsync(int masterTitleId, CancellationToken cancellationToken)
    {
        JsonElement status;
        try
        {
            using var req = Request(HttpMethod.Get, $"{Helper}/game/status?masterTitleId={masterTitleId}");
            using var res = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            status = doc.RootElement.Clone();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Could not reach the EA app on 127.0.0.1:3215. Make sure the EA app is running.", ex);
        }

        string? fallback = null;
        if (status.TryGetProperty("offers", out var offers) && offers.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in offers.EnumerateArray())
            {
                if (Str(o, "contentType") != "BASE_GAME") continue;
                var id = Str(o, "offerId");
                if (id is null) continue;
                if (Str(o, "state") == "INSTALLED" && Str(o, "playState") != "NOT_PLAYABLE")
                {
                    return id;
                }
                fallback ??= id;
            }
        }
        return fallback ?? throw new InvalidOperationException("The base game is not installed / ready in the EA app.");
    }

    public async Task LaunchAsync(string offerId, string commandLine, CancellationToken cancellationToken)
    {
        using var launchRequest = Request(HttpMethod.Post,
            $"{Helper}/game/launch?offerIds={Uri.EscapeDataString(offerId)}&cmdParams={Uri.EscapeDataString(commandLine)}");
        using var launch = await _http.SendAsync(launchRequest, cancellationToken).ConfigureAwait(false);
        var body = await launch.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!launch.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(body.Contains("ANOTHER_REQUEST_IS_ACTIVE")
                ? "The EA app still has an active launch request. Restart the EA app and try again."
                : $"Launch failed (HTTP {(int)launch.StatusCode}).");
        }

        var statusLink = StatusLink(body);
        if (statusLink is null) return;

        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            string? state;
            try
            {
                using var sreq = Request(HttpMethod.Get, statusLink);
                using var sres = await _http.SendAsync(sreq, cancellationToken).ConfigureAwait(false);
                var sbody = (await sres.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Trim();
                using var sdoc = JsonDocument.Parse(sbody);
                state = Str(sdoc.RootElement, "status");
            }
            catch (JsonException)
            {
                break;
            }

            if (state == "GAME_LAUNCH_FAILED")
            {
                throw new InvalidOperationException("The EA app could not start the game. Check it is installed and up to date.");
            }
            if (state is null || state.Contains("SUCCESS") || state.Contains("LAUNCHED") || state.Contains("RUNNING"))
            {
                break;
            }
            await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string? StatusLink(string launchBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(launchBody);
            return Str(doc.RootElement, "statuslink");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Origin", Origin);
        return req;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString()
            : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? v.ToString()
            : null
            : null;

    public void Dispose() => _http.Dispose();
}
