using System.Text.Json;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record Library(IReadOnlyList<OwnedGame> Owned, IReadOnlyList<OtherStoreGame> OtherStores, string? OtherStoresError);

public sealed record DlcStatus(OwnedGame Dlc, string Dir, bool Installed)
{
    public string CheckFile { get; init; } = "";

    public bool InBase { get; init; }

    public bool HasOldCopy { get; init; }

    public bool InBaseOf(string gameDir) =>
        InstalledBuild.ReadDlc(gameDir, Dlc.OfferId) == InstalledBuild.InBaseGame ||
        BaseGameMaps.PackOfFile(CheckFile) is { } pack && BaseGameMaps.Packs(gameDir).Contains(pack);

    private bool HasOwnFiles(string gameDir) =>
        CheckFile.Length > 0 && File.Exists(HostPath.Combine(gameDir, CheckFile)) && InstalledBuild.IsDlcComplete(Dir, Dlc.OfferId);

    public bool InstalledNow(string gameDir) => InBaseOf(gameDir) || HasOwnFiles(gameDir);

    public DlcStatus Refreshed(string gameDir)
    {
        var inBase = InBaseOf(gameDir);
        return this with { Installed = inBase || HasOwnFiles(gameDir), InBase = inBase, HasOldCopy = inBase && DlcsInBase.OwnFolder(gameDir, Dir) && Directory.Exists(Dir) };
    }
}

public sealed record ArtTarget(string Name, string Slug);

public sealed class LibraryService
{
    private readonly SnowSession _session;
    private readonly GameResolver _resolver;
    private readonly IWineEnvironment _wine;
    private readonly InstallLocator _locator;

    public LibraryService(SnowSession session, GameResolver resolver, IWineEnvironment wine, InstallLocator locator)
    {
        _session = session;
        _resolver = resolver;
        _wine = wine;
        _locator = locator;
    }

    public static string DefaultArtDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "art");

    public async Task<IReadOnlyList<GameInstall>> InstalledGamesAsync(CancellationToken cancellationToken = default) =>
        (await ProfilesAsync(cancellationToken).ConfigureAwait(false)).Select(p => _locator.Locate(p, null)).OfType<GameInstall>()
            .OrderBy(i => i.Profile.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    public async Task<GameProfile?> GameInAsync(string dir, CancellationToken cancellationToken = default) =>
        GameIn(dir, KnownGames.All.Select(g => GameCatalogCache.Load(g.Alias) is { } entry ? GameResolver.BuildProfile(g, entry) : null).OfType<GameProfile>(), _locator)
        ?? GameIn(dir, await ProfilesAsync(cancellationToken).ConfigureAwait(false), _locator);

    internal static GameProfile? GameIn(string dir, IEnumerable<GameProfile> profiles, InstallLocator locator)
    {
        var found = profiles.Where(p => locator.Validate(p, dir) is not null).ToList();
        var manifest = InstallerManifest.Load(dir);
        return found.FirstOrDefault(p => manifest?.IsFor(p) == true) ?? (found.Count == 1 ? found[0] : null);
    }

    private async Task<List<GameProfile>> ProfilesAsync(CancellationToken cancellationToken)
    {
        var library = await GetAsync(otherStores: true, cancellationToken).ConfigureAwait(false);
        var profiles = (await _resolver.ResolveOwnedAsync(library.Owned, null, cancellationToken).ConfigureAwait(false)).Values.ToList();
        foreach (var other in library.OtherStores)
            if (await _resolver.ResolveAsync(other.Slug, null, cancellationToken).ConfigureAwait(false) is { } p && profiles.All(x => x.Id != p.Id))
                profiles.Add(p);
        return profiles;
    }

    public async Task<Library> GetAsync(bool otherStores = true, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await GetAsync(sal, otherStores, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Library?> GetForAccountAsync(string accountId, bool otherStores = true, CancellationToken cancellationToken = default)
    {
        using var sal = await _session.CreateSalForAsync(accountId, cancellationToken).ConfigureAwait(false);
        return sal is null ? null : await GetAsync(sal, otherStores, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Library> GetAsync(SalGraphQlClient sal, bool otherStores, CancellationToken cancellationToken)
    {
        var owned = await new EntitlementService(sal).GetOwnedGamesAsync(cancellationToken).ConfigureAwait(false);
        if (!otherStores) return new Library(owned, Array.Empty<OtherStoreGame>(), null);
        try
        {
            return new Library(owned, await OtherStoreGames.FindAsync(sal, owned, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new Library(owned, Array.Empty<OtherStoreGame>(), ex.Message);
        }
    }

    public async Task<IReadOnlyList<OwnedGame>> GetOwnedExtraContentAsync(CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await new EntitlementService(sal).GetOwnedExtraContentAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DlcStatus>> FindDlcsAsync(GameProfile profile, string gameDir, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await FindDlcsAsync(sal, profile, gameDir, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IReadOnlyList<DlcStatus>> FindDlcsAsync(SalGraphQlClient sal, GameProfile profile, string gameDir, CancellationToken cancellationToken = default)
    {
        var dlcs = new List<DlcStatus>();
        foreach (var (dlc, entry) in await OwnedDlcsAsync(sal, profile, cancellationToken).ConfigureAwait(false))
        {
            var dir = HostPath.Combine(gameDir, entry.InstallationDirectory);
            var status = new DlcStatus(dlc, dir, false) { CheckFile = entry.ExecutableName };
            dlcs.Add(status.Refreshed(gameDir));
        }
        return dlcs;
    }

    public async Task<IReadOnlyList<string>> OwnedDlcNamesAsync(GameProfile profile, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return (await OwnedDlcsAsync(sal, profile, cancellationToken).ConfigureAwait(false)).Select(d => d.Dlc.Name ?? d.Dlc.OfferId).ToList();
    }

    private static readonly Dictionary<string, string> ExpansionGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        [KnownGames.Bf3.Alias] = "BF3PC", [KnownGames.Bf4.Alias] = "BF4PC", [KnownGames.Bfh.Alias] = "HavanaPC",
    };

    private static async Task<List<(OwnedGame Dlc, GameCatalogEntry Entry)>> OwnedDlcsAsync(SalGraphQlClient sal, GameProfile profile, CancellationToken cancellationToken)
    {
        var catalog = new GameCatalog(new ContentService(sal));
        var owned = new List<(OwnedGame, GameCatalogEntry)>();
        var extras = (await new EntitlementService(sal).GetOwnedExtraContentAsync(cancellationToken).ConfigureAwait(false)).ToList();
        if (ExpansionGroups.GetValueOrDefault(profile.Id) is { } group)
        {
            try { extras.AddRange(await OtherStoreGames.FindExpansionsAsync(sal, group, profile.MasterTitleId, extras.Where(d => d.Downloadable).Select(d => d.OfferId).ToList(), cancellationToken).ConfigureAwait(false)); }
            catch (SalGraphQlException) { }
        }
        foreach (var dlc in extras.Where(d => d.Downloadable).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var entry = await catalog.ResolveAsync(dlc.OfferId, cancellationToken).ConfigureAwait(false);
            if (entry is not null && entry.MasterTitleId == profile.MasterTitleId) owned.Add((dlc, entry));
        }
        return owned;
    }

    public async Task<IReadOnlyList<ArtTarget>?> FindArtTargetsAsync(string? query, IReporter reporter, CancellationToken cancellationToken = default)
    {
        var library = await GetAsync(true, cancellationToken).ConfigureAwait(false);
        if (library.OtherStoresError is { } error) reporter.Warn($"(Couldn't check for games from other stores: {error})");

        if (query is null)
        {
            var all = library.Owned.Where(g => !string.IsNullOrEmpty(g.GameSlug)).Select(g => new ArtTarget(g.Name ?? g.GameSlug!, g.GameSlug!)).ToList();
            foreach (var g in library.OtherStores) all.Add(new ArtTarget(g.Name, g.Slug));
            return all.DistinctBy(t => t.Slug).ToList();
        }

        var querySlug = KnownGames.ByAlias(query)?.Slug ?? query;
        if (library.OtherStores.FirstOrDefault(g => g.Matches(querySlug) || g.Matches(query)) is { } other)
            return new[] { new ArtTarget(other.Name, other.Slug) };

        var match = GameResolver.FindOwned(library.Owned, querySlug);
        if (match.Game is { GameSlug: { Length: > 0 } slug } game) return new[] { new ArtTarget(game.Name ?? slug, slug) };
        if (match.Candidates.Count > 1)
        {
            reporter.Warn($"'{query}' matches several owned games - be more specific:");
            foreach (var h in match.Candidates) reporter.Warn($"  {h.Name}   (slug: {h.GameSlug})");
        }
        return null;
    }

    public async Task<JsonElement> GetArtRawAsync(string slug, CancellationToken cancellationToken = default)
    {
        using var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false);
        return await new GameArtService(sal).GetRawAsync(slug, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<string> Saved, int Failed)> SaveArtAsync(
        ArtTarget target, string outRoot, IReporter reporter, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<GameArtImage> images;
        using (var sal = await RequireSalAsync(cancellationToken).ConfigureAwait(false))
            images = await new GameArtService(sal).GetAsync(target.Slug, cancellationToken).ConfigureAwait(false);

        var saved = new List<string>();
        var failed = 0;
        if (images.Count == 0) return (saved, 0);
        var dir = Path.Combine(outRoot, target.Slug);
        Directory.CreateDirectory(dir);
        using var http = Snow.Core.Net.SnowHttp.Create();
        foreach (var image in images)
        {
            try
            {
                using var response = await http.GetAsync(image.Url, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var ext = response.Content.Headers.ContentType?.MediaType switch
                {
                    "image/png" => ".png",
                    "image/jpeg" => ".jpg",
                    "image/webp" => ".webp",
                    "image/svg+xml" => ".svg",
                    _ => Path.GetExtension(new Uri(image.Url).AbsolutePath) is { Length: > 1 and <= 5 } e ? e : ".img",
                };
                var file = Path.Combine(dir, image.Name + ext);
                await File.WriteAllBytesAsync(file, await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                saved.Add(file);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                reporter.Warn($"{target.Name}: {image.Name} failed: {ex.Message}");
                failed++;
            }
        }
        return (saved, failed);
    }


    private async Task<SalGraphQlClient> RequireSalAsync(CancellationToken cancellationToken) =>
        await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new NotSignedInException();
}

public sealed class NotSignedInException : Exception
{
    public NotSignedInException() : base("Not signed in. Run: snow login") { }
}
