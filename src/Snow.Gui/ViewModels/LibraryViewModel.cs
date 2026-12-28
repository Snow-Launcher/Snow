using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Snow.App;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public enum LibraryFilter { All, Installed, Updates, EaPlay }

public sealed class LibraryViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly Snow.Core.Auth.AccountStore _accounts;
    private readonly GameOwners _owners;
    private readonly GameResolver _resolver;
    private readonly InstallLocator _locator;
    private readonly GameUpdates _updates;
    private readonly AppHost _host;
    private readonly GuiReporter _reporter;
    private readonly EaPlayMembership _eaPlay;
    private readonly EaPlayCatalogCache _catalog;
    private readonly ISettingsStore _settings;
    private readonly List<GameTileViewModel> _all = new();
    private LibraryFilter _filter = LibraryFilter.All;
    private bool _isLoading;
    private string? _error;

    public LibraryViewModel(LibraryService library, GameResolver resolver, InstallLocator locator, GameUpdates updates, AppHost host, GuiReporter reporter,
        Snow.Core.Auth.AccountStore accounts, GameOwners owners, EaPlayMembership eaPlay, EaPlayCatalogCache catalog, ISettingsStore settings, EaPlayVault vault)
    {
        _catalog = catalog;
        _settings = settings;
        _vault = vault;
        _eaPlay = eaPlay;
        _accounts = accounts;
        _owners = owners;
        _host = host;
        _reporter = reporter;
        _library = library;
        _resolver = resolver;
        _locator = locator;
        _updates = updates;
        RetryCommand = new Command(() => UiTask.Run(LoadAsync()));
        host.DownloadChanged += job =>
        {
            if (job.State == JobState.Done && job.Kind is JobKind.Update or JobKind.Repair && SetHasUpdate(job.Game, false)) UpdatesChanged();
            if (job.State is JobState.Done or JobState.Failed && job.Kind is JobKind.Install or JobKind.Update or JobKind.Repair or JobKind.Setup) Relocate(job.Game);
        };
        host.UpdatesFound += MarkUpdates;
    }

    public void Relocate(string? gameId)
    {
        if (gameId is null) return;
        var changed = false;
        for (var i = 0; i < _all.Count; i++)
        {
            var old = _all[i];
            if (old.IsCatalog || old.Profile is not { } p || !string.Equals(p.Id, gameId, StringComparison.OrdinalIgnoreCase)) continue;
            var now = Rebuilt(old, p);
            if (now.HasSameInstall(old)) continue;
            now.Cover = old.Cover;
            now.HasUpdate = old.HasUpdate && now.Install is not null;
            _all[i] = now;
            changed = true;
            Replaced?.Invoke(old, now);
        }
        if (!changed) return;
        RefreshPlaying();
        Refilter();
    }

    private readonly EaPlayVault _vault;

    public event Action<GameTileViewModel>? OpenRequested;

    public event Action<GameTileViewModel, GameTileViewModel>? Replaced;

    public void Open(GameTileViewModel tile) => OpenRequested?.Invoke(tile);

    public ObservableCollection<GameTileViewModel> Games { get; } = new();

    public IReadOnlyList<GameInstall> Installed =>
        _all.Where(t => !t.IsCatalog).Select(t => t.Install).OfType<GameInstall>().DistinctBy(i => i.Profile.Id, StringComparer.OrdinalIgnoreCase).ToList();

    public Command RetryCommand { get; }

    public bool IsLoading { get => _isLoading; private set { if (Set(ref _isLoading, value)) OnPropertyChanged(nameof(IsEmpty)); } }

    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }

    public bool HasError => Error is not null;

    public bool IsEmpty => !IsLoading && !HasError && Games.Count == 0;

    public string EmptyText => _filter switch
    {
        LibraryFilter.Installed => "No games installed yet.",
        LibraryFilter.Updates => "Every installed game is up to date.",
        LibraryFilter.EaPlay => "No EA Play games.",
        _ => "This account owns no games.",
    };

    public GameTileViewModel? TileFor(string profileId) => _all.FirstOrDefault(t => string.Equals(t.Profile?.Id, profileId, StringComparison.OrdinalIgnoreCase));

    public GameTileViewModel? Current(GameTileViewModel tile) =>
        _all.FirstOrDefault(t => t.IsCatalog == tile.IsCatalog && string.Equals(t.Slug, tile.Slug, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyCollection<string> OwnedSlugs => _all.Where(t => !t.IsCatalog).Select(t => t.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> OwnedGameIds => _all.Where(t => t.Profile is not null).Select(t => t.Profile!.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public int AllCount => _all.Count;
    public int InstalledCount => _all.Count(g => g.IsInstalled);
    public int UpdatesCount => _all.Count(g => g.HasUpdate);

    public bool ShowAll { get => _filter == LibraryFilter.All; set { if (value) SetFilter(LibraryFilter.All); } }
    public bool ShowInstalled { get => _filter == LibraryFilter.Installed; set { if (value) SetFilter(LibraryFilter.Installed); } }
    public bool ShowUpdates { get => _filter == LibraryFilter.Updates; set { if (value) SetFilter(LibraryFilter.Updates); } }
    public bool ShowEaPlay { get => _filter == LibraryFilter.EaPlay; set { if (value) SetFilter(LibraryFilter.EaPlay); } }
    public int EaPlayCount => _all.Count(g => g.HasEaPlayLabel);
    public bool HasEaPlayFilter => _all.Any(g => g.IsCatalog);

    public event Action? Loaded;

    private static string SnapshotPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "library.json");

    private sealed record SnapshotEntry(string Name, string Slug, GameProfile? Profile, IReadOnlyList<GameOwner>? Owners = null,
        bool EaPlay = false, DateTimeOffset? EaPlayUntil = null, bool EaPlayTrial = false);

    public async Task LoadAsync()
    {
        if (IsLoading) return;
        Error = null;
        if (_all.Count == 0 && await Task.Run(LoadSnapshot) is { Count: > 0 } kept)
        {
            Show(kept);
            UiTask.Run(LoadCoversAsync());
        }
        IsLoading = _all.Count == 0;
        try
        {
            var previous = _all.Where(t => !t.IsCatalog).ToList();
            var tiles = await Task.Run(() => BuildTilesAsync(previous));
            Show(tiles);
            HasEaPlay = _activeHasEaPlay;
            await Task.Run(() => SaveSnapshot(tiles));
        }
        catch (NotSignedInException) when (_all.Count == 0)
        {
            Error = "You're not signed in.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException
                                       or SalGraphQlException or JsonException)
        {
            if (_all.Count == 0) Error = $"Couldn't load your library: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
        if (HasError) return;
        await Task.WhenAll(LoadCoversAsync(), CheckUpdatesAsync());
    }

    private void Show(List<GameTileViewModel> tiles)
    {
        var known = _all.ToDictionary(t => t.Slug, StringComparer.OrdinalIgnoreCase);
        foreach (var tile in tiles)
        {
            if (!known.TryGetValue(tile.Slug, out var old)) continue;
            tile.Cover ??= old.Cover;
            tile.HasUpdate = old.HasUpdate;
        }
        var lastFound = UpdateWatch.Last().Updates.Select(u => u.GameId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in tiles)
            if (tile.Install is not null && tile.Profile is { } p && lastFound.Contains(p.Id)) tile.HasUpdate = true;
        _all.Clear();
        _all.AddRange(tiles);
        RefreshPlaying();
        _owners.Set(tiles.Where(t => !t.IsCatalog).Select(t => ((IEnumerable<string>)new[] { t.Slug, t.Profile?.Id ?? "", t.Profile?.GameSlug ?? "" }, t.Owners)));
        if (_filter == LibraryFilter.EaPlay && !HasEaPlayFilter) SetFilter(LibraryFilter.All);
        Refilter();
        Loaded?.Invoke();
    }

    public void RefreshPlaying()
    {
        var running = _host.Sessions.Select(s => s.Game.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var vu = running.Contains("vu");
        foreach (var tile in _all)
        {
            var id = tile.Profile?.Id;
            tile.PlayingVu = vu && id == KnownGames.Bf3.Alias && !running.Contains(id);
            tile.IsPlaying = id is not null && (running.Contains(id) || tile.PlayingVu);
        }
    }

    private List<GameTileViewModel> KeepKnown(List<GameTileViewModel> tiles, IReadOnlyList<GameTileViewModel> before, string? otherStoresError)
    {
        var known = before.Where(t => t.Profile is not null).GroupBy(t => t.Slug, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var kept = tiles.Select(t => t.Profile is null && known.TryGetValue(t.Slug, out var old)
            ? Rebuilt(t, old.Profile) : t).ToList();
        if (otherStoresError is null) return kept;
        var listed = kept.Select(t => t.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = before.Where(t => !listed.Contains(t.Slug)).ToList();
        if (missing.Count == 0) return kept;
        _reporter.Background.Warn($"Couldn't check your games from other stores ({otherStoresError}); showing the ones Snow already knew.");
        kept.AddRange(missing.Select(t => Rebuilt(t, t.Profile)));
        return kept;
    }

    private List<GameTileViewModel>? LoadSnapshot()
    {
        try
        {
            if (!File.Exists(SnapshotPath)) return null;
            var entries = JsonSerializer.Deserialize<List<SnapshotEntry>>(File.ReadAllText(SnapshotPath));
            return entries?.Select(e => Tile(e.Name, e.Slug, e.Profile, e.Owners ?? [], e.EaPlay, e.EaPlayUntil, e.EaPlayTrial))
                .OrderBy(t => t.IsInstalled ? 0 : 1).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    private static void SaveSnapshot(List<GameTileViewModel> tiles)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
            File.WriteAllText(SnapshotPath, JsonSerializer.Serialize(tiles.Where(t => !t.IsCatalog).Select(t => new SnapshotEntry(t.StoreName, t.Slug, t.Profile, t.Owners, t.IsEaPlay, t.EaPlayUntil, t.IsEaPlayTrial)).ToList()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    private async Task<List<GameTileViewModel>> BuildTilesAsync(List<GameTileViewModel> previous)
    {
        var accounts = (await _accounts.ListAsync(CancellationToken.None).ConfigureAwait(false)).OrderBy(a => a.IsActive ? 0 : 1).ToList();
        var libraries = await Task.WhenAll(accounts.Select(async a =>
        {
            if (a.IsActive) return (Account: a, Library: (Library?)await _library.GetAsync(otherStores: true).ConfigureAwait(false));
            try { return (Account: a, Library: await _library.GetForAccountAsync(a.Id).ConfigureAwait(false)); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or JsonException
                                           or SalGraphQlException) { return (Account: a, Library: null); }
        })).ConfigureAwait(false);
        if (libraries.Length == 0) throw new NotSignedInException();

        var owned = new Dictionary<string, OwnedGame>(StringComparer.OrdinalIgnoreCase);
        var bought = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var eaPlayUntil = new Dictionary<string, DateTimeOffset?>(StringComparer.OrdinalIgnoreCase);
        var others = new List<OtherStoreGame>();
        var ownersBySlug = new Dictionary<string, List<GameOwner>>(StringComparer.OrdinalIgnoreCase);
        void Own(string slug, Snow.Core.Auth.AccountSummary a)
        {
            if (!ownersBySlug.TryGetValue(slug, out var list)) ownersBySlug[slug] = list = new();
            if (list.All(o => o.AccountId != a.Id)) list.Add(new GameOwner(a.Id, a.DisplayName ?? a.Id));
        }
        foreach (var (account, library) in libraries)
        {
            if (library is null) continue;
            var mine = OwnedGame.OwnedFirst(library.Owned.Where(g => !string.IsNullOrEmpty(g.GameSlug)));
            var membership = mine.Any(g => g.IsVault) ? await _eaPlay.GetAsync(account.Id).ConfigureAwait(false) : null;
            foreach (var group in mine.GroupBy(g => g.TileSlug!, StringComparer.OrdinalIgnoreCase))
            {
                var slug = group.Key;
                if (!owned.TryGetValue(slug, out var kept) || group.First().Precedence < kept.Precedence) owned[slug] = group.First();
                if (!EaPlayAccess.OnlyThroughEaPlay(group))
                {
                    if (!bought.TryGetValue(slug, out var buyers)) bought[slug] = buyers = new(StringComparer.Ordinal);
                    buyers.Add(account.Id);
                }
                else if (EaPlayAccess.Until(group, membership) is { } until && (eaPlayUntil.GetValueOrDefault(slug) is not { } known || until > known))
                    eaPlayUntil[slug] = until;
                Own(slug, account);
            }
            foreach (var other in library.OtherStores)
            {
                var key = "other:" + other.Slug;
                if (!ownersBySlug.ContainsKey(key)) others.Add(other);
                Own(key, account);
            }
        }
        var profiles = await _resolver.ResolveOwnedAsync(owned.Values, _reporter.Background).ConfigureAwait(false);

        var tiles = new List<GameTileViewModel>();
        foreach (var (slug, game) in owned)
        {
            var buyers = bought.GetValueOrDefault(slug);
            var owners = ownersBySlug[slug].OrderBy(o => buyers?.Contains(o.AccountId) == true ? 0 : 1).ToList();
            tiles.Add(Tile(game.Name, slug, profiles.GetValueOrDefault(game.GameSlug!), owners, buyers is null, eaPlayUntil.GetValueOrDefault(slug), game.IsEaPlayTrial));
        }
        var extra = new List<(OtherStoreGame Game, List<GameOwner> Owners)>();
        foreach (var other in others)
        {
            var owners = ownersBySlug["other:" + other.Slug];
            if (tiles.FindIndex(t => other.Matches(t.Slug)) is >= 0 and var at)
            {
                var same = tiles[at];
                var merged = owners.Concat(same.Owners).DistinctBy(o => o.AccountId).ToList();
                if (same.HasEaPlayLabel) tiles[at] = Tile(same.StoreName, same.Slug, same.Profile, merged);
                else same.Owners = same.Owners.Concat(owners).DistinctBy(o => o.AccountId).ToList();
            }
            else extra.Add((other, owners));
        }
        var otherProfiles = await Task.WhenAll(extra.Select(o => _resolver.ResolveAsync(o.Game.Slug))).ConfigureAwait(false);
        for (var i = 0; i < extra.Count; i++)
        {
            var other = extra[i].Game;
            tiles.Add(Tile(other.Name, other.Slug, otherProfiles[i], extra[i].Owners));
        }
        var otherStoresError = libraries.Select(l => l.Library?.OtherStoresError).FirstOrDefault(e => e is not null);
        tiles = KeepKnown(tiles, previous.Count > 0 ? previous : LoadSnapshot() ?? [], otherStoresError);
        var sorted = tiles.OrderBy(t => t.IsInstalled ? 0 : 1).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (accounts.FirstOrDefault(a => a.IsActive) is { } active) sorted.AddRange(await CatalogTilesAsync(active.Id, sorted).ConfigureAwait(false));
        return sorted;
    }

    private volatile bool _activeHasEaPlay;
    private bool _hasEaPlay;

    public bool HasEaPlay { get => _hasEaPlay; private set => Set(ref _hasEaPlay, value); }

    public bool ShowEaPlayCatalog
    {
        get => _settings.Load().EaPlayInLibrary;
        set
        {
            if (value == ShowEaPlayCatalog) return;
            _settings.Update(s => s with { EaPlayInLibrary = value });
            OnPropertyChanged();
            EaPlaySettingChanged();
        }
    }

    private async Task<IReadOnlyList<GameTileViewModel>> CatalogTilesAsync(string accountId, IReadOnlyList<GameTileViewModel> library)
    {
        try
        {
            var membership = await _eaPlay.GetAsync(accountId).ConfigureAwait(false);
            _activeHasEaPlay = membership is not null;
            if (membership is null || !_settings.Load().EaPlayInLibrary) return [];
            var tier = EaPlayVault.TierOf(membership);
            var catalog = await _catalog.GetAsync(tier).ConfigureAwait(false);
            var slugs = library.SelectMany(t => new[] { t.Slug, t.Profile?.GameSlug ?? "" });
            return EaPlayVault.ToShow(_settings.Load().EaPlayInLibrary, membership, tier, catalog, slugs, library.Select(t => t.Name).ToList())
                .Select(g => CatalogTile(g, membership.End)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException
                                       or SalGraphQlException or JsonException)
        {
            return [];
        }
    }

    private GameTileViewModel CatalogTile(VaultGame game, DateTimeOffset until)
    {
        var tile = new GameTileViewModel(CleanName(game.Name), game.Slug, null, null)
        {
            StoreName = game.Name, IsEaPlay = true, EaPlayUntil = until, CatalogGame = game,
        };
        tile.AddCommand = new Command(() => UiTask.Run(AddAsync(tile)));
        tile.PlayCommand = tile.AddCommand;
        return tile;
    }

    private void EaPlaySettingChanged()
    {
        if (_settings.Load().EaPlayInLibrary) UiTask.Run(LoadAsync());
        else if (_all.Any(t => t.IsCatalog)) Show(_all.Where(t => !t.IsCatalog).ToList());
    }

    private async Task AddAsync(GameTileViewModel tile)
    {
        if (tile.CatalogGame is not { } game || tile.IsAdding) return;
        tile.IsAdding = true;
        try
        {
            var added = await Task.Run(() => _vault.AddAsync(game));
            if (!added.InLibrary) { _reporter.Warn(added.Describe(tile.Name)); return; }
            _reporter.Info(added.Describe(tile.Name));
            await LoadAsync();
            var now = _all.FirstOrDefault(t => !t.IsCatalog &&
                (string.Equals(t.Slug, tile.Slug, StringComparison.OrdinalIgnoreCase) || game.IsPackageOf([t.Name])));
            if (now is null) { _reporter.Info($"{tile.Name} shows in your library once EA lists it."); return; }
            Replaced?.Invoke(tile, now);
            if (!now.IsInstalled) await PlayAsync(now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSignedInException
                                       or SalGraphQlException or JsonException)
        {
            _reporter.Warn($"Couldn't add {tile.Name}: {ex.Message}");
        }
        finally
        {
            tile.IsAdding = false;
        }
    }

    private GameTileViewModel Rebuilt(GameTileViewModel tile, GameProfile? profile) =>
        Tile(tile.StoreName, tile.Slug, profile, tile.Owners, tile.IsEaPlay, tile.EaPlayUntil, tile.IsEaPlayTrial);

    private GameTileViewModel Tile(string name, string slug, GameProfile? profile, IReadOnlyList<GameOwner> owners,
        bool eaPlay = false, DateTimeOffset? eaPlayUntil = null, bool eaPlayTrial = false)
    {
        var install = profile is null ? null : _locator.Locate(profile, null);
        var tile = new GameTileViewModel(CleanName(name), slug, profile, install)
        {
            StoreName = name, Owners = owners, IsEaPlay = eaPlay, EaPlayUntil = eaPlayUntil, IsEaPlayTrial = eaPlayTrial,
        };
        tile.PlayCommand = new Command(() => UiTask.Run(PlayAsync(tile)));
        return tile;
    }

    internal static string CleanName(string name) => GameNames.Clean(name);

    private async Task PlayAsync(GameTileViewModel tile)
    {
        if (tile.EaPlayEnded) { _reporter.Warn($"{tile.Name}: {EaPlayAccess.EndedReason}"); return; }
        if (tile.Profile is not { } profile) { _reporter.Warn($"Snow doesn't know how to start {tile.Name} yet."); return; }
        if (!tile.IsInstalled)
        {
            if (!await _host.QueueForAsync(profile, new DownloadJob { Kind = JobKind.Install, Game = profile.Id, Label = tile.Name })
                && _host.Host is null)
                _reporter.Warn("Downloads run in the Snow started in a terminal (snow serve).");
            return;
        }
        if (LaunchService.StartsThroughBattlelog(profile.Id))
        {
            if (await Links.OpenBattlelogAsync(profile.Id) is { } problem) _reporter.Warn($"Battlelog: {problem}");
            return;
        }
        await _host.LaunchAsync(profile, null);
    }

    private readonly HashSet<string> _artFetched = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadCoversAsync()
    {
        foreach (var tile in _all.Where(t => t.Cover is null).ToList())
        {
            var file = Path.Combine(LibraryService.DefaultArtDirectory, tile.Slug, "cover.jpg");
            if (!File.Exists(file) && _artFetched.Add(tile.Slug))
            {
                try
                {
                    await Task.Run(() => _library.SaveArtAsync(new ArtTarget(tile.Name, tile.Slug), LibraryService.DefaultArtDirectory, NullReporter.Instance));
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException or JsonException) { }
            }
            if (!File.Exists(file)) continue;
            try
            {
                tile.Cover = await Task.Run(() => new Bitmap(file));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { }
        }
    }

    private void MarkUpdates(IReadOnlyList<UpdateNotice> found)
    {
        foreach (var u in found)
            SetHasUpdate(u.GameId, true);
        UpdatesChanged();
    }

    private void UpdatesChanged()
    {
        OnPropertyChanged(nameof(UpdatesCount));
        if (_filter == LibraryFilter.Updates) Refilter();
    }

    private bool SetHasUpdate(string? gameId, bool hasUpdate)
    {
        if (gameId is null) return false;
        var changed = false;
        foreach (var tile in _all)
        {
            if (tile.IsCatalog || tile.Profile is not { } p || !string.Equals(p.Id, gameId, StringComparison.OrdinalIgnoreCase)) continue;
            var now = hasUpdate && tile.Install is not null;
            if (tile.HasUpdate == now) continue;
            tile.HasUpdate = now;
            changed = true;
        }
        return changed;
    }

    private const int ParallelUpdateChecks = 4;

    private bool _checkingUpdates;

    private async Task CheckUpdatesAsync()
    {
        if (_checkingUpdates || DateTimeOffset.Now - UpdateWatch.Last().LastCheck < UpdateWatch.Interval) return;
        _checkingUpdates = true;
        try
        {
            using var slots = new SemaphoreSlim(ParallelUpdateChecks);
            var found = new System.Collections.Concurrent.ConcurrentBag<UpdateNotice>();
            var failed = 0;
            var installed = _all.Where(t => !t.IsCatalog && t.Install is not null && t.Profile is not null)
                .Select(t => (Profile: t.Profile!, t.Install!.InstallDir)).DistinctBy(t => t.Profile.Id, StringComparer.OrdinalIgnoreCase).ToList();
            await Task.WhenAll(installed.Select(async game =>
            {
                await slots.WaitAsync();
                try
                {
                    var check = await Task.Run(() => _updates.CheckUpdateAsync(game.Profile, game.InstallDir));
                    if (SetHasUpdate(game.Profile.Id, check.State == UpdateState.Available || check.Dlcs.Count > 0)) OnPropertyChanged(nameof(UpdatesCount));
                    if (check.State == UpdateState.Available)
                        found.Add(new UpdateNotice(game.Profile.Id, game.Profile.DisplayName,
                            check.BaseUpToDate ? null : check.Installed, check.BaseUpToDate ? null : check.Live));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Interlocked.Increment(ref failed); }
                finally { slots.Release(); }
            }));
            if (failed == 0) UpdateWatch.Record([.. found]);
        }
        finally { _checkingUpdates = false; }
        UpdatesChanged();
    }

    private void SetFilter(LibraryFilter filter)
    {
        if (_filter == filter) return;
        _filter = filter;
        OnPropertyChanged(nameof(ShowAll));
        OnPropertyChanged(nameof(ShowInstalled));
        OnPropertyChanged(nameof(ShowUpdates));
        OnPropertyChanged(nameof(ShowEaPlay));
        OnPropertyChanged(nameof(EmptyText));
        Refilter();
    }

    private void Refilter()
    {
        Games.Clear();
        foreach (var tile in _all.Where(t => _filter switch
                 {
                     LibraryFilter.Installed => t.IsInstalled,
                     LibraryFilter.Updates => t.HasUpdate,
                     LibraryFilter.EaPlay => t.HasEaPlayLabel,
                     _ => true,
                 }))
            Games.Add(tile);
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(InstalledCount));
        OnPropertyChanged(nameof(UpdatesCount));
        OnPropertyChanged(nameof(EaPlayCount));
        OnPropertyChanged(nameof(HasEaPlayFilter));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
