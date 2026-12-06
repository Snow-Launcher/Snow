using System.Text.Json;

namespace Snow.Content.Library;

public sealed record GameArtImage(string Name, string Url);

public sealed class GameArtService
{
    private readonly SalGraphQlClient _sal;

    public GameArtService(SalGraphQlClient sal) => _sal = sal;

    public async Task<JsonElement> GetRawAsync(string gameSlug, CancellationToken cancellationToken) =>
        await _sal.QueryAsync(
            PersistedQueries.GameImages,
            PersistedQueries.Load(PersistedQueries.GameImages),
            new { gameSlug, locale = "en" }, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<GameArtImage>> GetAsync(string gameSlug, CancellationToken cancellationToken)
    {
        var data = await GetRawAsync(gameSlug, cancellationToken).ConfigureAwait(false);
        if (!data.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object)
            return Array.Empty<GameArtImage>();

        var images = new List<GameArtImage>();
        void Add(string name, JsonElement parent, params string[] path)
        {
            var node = parent;
            foreach (var key in path)
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(key, out node)) return;
            if (node.ValueKind == JsonValueKind.String && node.GetString() is { Length: > 0 } url && images.All(i => i.Url != url))
                images.Add(new GameArtImage(name, url));
        }

        Add("cover", game, "packArt", "aspect9x16Image", "path");
        Add("cover-wide", game, "packArt", "aspect2x1Image", "path");
        Add("keyart", game, "keyArt", "largestImage", "path");
        Add("keyart", game, "keyArt", "path");
        Add("keyart-16x9", game, "keyArt", "aspect16x9Image", "path");
        Add("keyart-9x16", game, "keyArt", "aspect9x16Image", "path");
        Add("keyart-1x1", game, "keyArt", "aspect1x1Image", "path");
        Add("logo", game, "primaryLogo", "largestImage", "path");
        Add("logo", game, "primaryLogo", "path");
        return images;
    }
}
