using System.Text.Json;

namespace Snow.Content.Library;

public sealed class ContentService
{
    private readonly SalGraphQlClient _sal;

    public ContentService(SalGraphQlClient sal) => _sal = sal;

    public async Task<JsonElement> GetLegacyCatalogRawAsync(
        IReadOnlyList<string> offerIds, string? locale, CancellationToken cancellationToken)
    {
        object variables = string.IsNullOrEmpty(locale) ? new { offerIds } : new { offerIds, locale };
        var data = await _sal.QueryAsync(
            PersistedQueries.GetLegacyCatalogDefs,
            PersistedQueries.Load(PersistedQueries.GetLegacyCatalogDefs),
            variables, cancellationToken).ConfigureAwait(false);
        return data.TryGetProperty("legacyOffers", out var arr) ? arr.Clone() : default;
    }

    public async Task<IReadOnlyList<GameBuild>> GetBuildsAsync(string offerId, CancellationToken cancellationToken)
    {
        var data = await _sal.QueryAsync(
            PersistedQueries.AvailableBuilds,
            PersistedQueries.Load(PersistedQueries.AvailableBuilds),
            new { offerId }, cancellationToken).ConfigureAwait(false);

        var builds = new List<GameBuild>();
        if (data.TryGetProperty("availableBuilds", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in arr.EnumerateArray())
            {
                var id = Str(b, "buildId");
                if (id is null) continue;
                builds.Add(new GameBuild(id, Str(b, "downloadType"), Str(b, "gameVersion"), Str(b, "buildLiveDate")));
            }
        }
        return builds;
    }

    public async Task<GameBuild?> GetLiveBuildAsync(string offerId, CancellationToken cancellationToken)
    {
        var builds = await GetBuildsAsync(offerId, cancellationToken).ConfigureAwait(false);
        return builds.FirstOrDefault(b => b.IsLive) ?? (builds.Count > 0 ? builds[0] : null);
    }

    public async Task<GameBuild?> GetBuildAsync(string offerId, string? buildId, CancellationToken cancellationToken) =>
        buildId is null or BuildChoice.Live
            ? await GetLiveBuildAsync(offerId, cancellationToken).ConfigureAwait(false)
            : (await GetBuildsAsync(offerId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(b => b.BuildId == buildId);

    public async Task<DownloadLocation?> GetDownloadUrlAsync(
        string offerId, string? buildId, CancellationToken cancellationToken)
    {
        JsonElement data;
        try
        {
            data = await _sal.QueryAsync(
                PersistedQueries.DownloadUrl,
                PersistedQueries.Load(PersistedQueries.DownloadUrl),
                new { offerId, buildId }, cancellationToken).ConfigureAwait(false);
        }
        catch (SalGraphQlException ex) when (DownloadLimitException.Matches(ex.Message))
        {
            throw new DownloadLimitException();
        }

        if (data.TryGetProperty("downloadUrl", out var dl) && dl.ValueKind == JsonValueKind.Object)
        {
            var url = Str(dl, "url");
            if (url is not null) return new DownloadLocation(url, Str(dl, "syncUrl"));
        }
        return null;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
