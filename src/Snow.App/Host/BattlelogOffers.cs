using System.Collections.Concurrent;
using Snow.Core.Game;
using Snow.Core.Platform;
using Snow.LocalServer.Battlelog;

namespace Snow.App;

internal sealed class BattlelogOffers(SnowSession session, Func<IReadOnlyDictionary<string, GameProfile>> games, LaunchTools tools)
{
    private const string Subscription = "@subscription";
    private const string FallbackVersion = "1.0.0.0";
    private static readonly TimeSpan InstallKeep = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DlcKeep = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FirstDlcWait = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<int, string> Bf3PackOffers = new()
    {
        [BackToKarkand] = "OFB-EAST:41331", [2] = "OFB-EAST:50631", [3] = "OFB-EAST:51080", [4] = "OFB-EAST:55172", [5] = "OFB-EAST:109546437",
    };
    private const int BackToKarkand = 1;

    private readonly ConcurrentDictionary<string, (string? Dir, string Version, DateTime At)> _installs = new();
    private readonly ConcurrentDictionary<string, (IReadOnlyList<DlcStatus> Dlcs, DateTime At)> _dlcs = new();
    private readonly ConcurrentDictionary<string, Lazy<Task>> _loading = new();

    public async Task<IReadOnlyList<BattlelogOffer>> ForAsync(int masterTitleId)
    {
        var owned = games().Where(g => g.Value.MasterTitleId == masterTitleId).ToList();
        if (owned.Count == 0) return [];
        var profile = owned[0].Value;
        var (dir, version) = Install(profile);
        if (!_dlcs.TryGetValue(profile.Id, out var known) || DateTime.UtcNow - known.At > DlcKeep)
        {
            var load = Load(profile, dir);
            if (known.Dlcs is null)
            {
                await Task.WhenAny(load, Task.Delay(FirstDlcWait)).ConfigureAwait(false);
                _dlcs.TryGetValue(profile.Id, out known);
            }
        }
        List<(string, string, bool)> dlcs;
        using (tools.Wine.ForGame(profile.Id))
            dlcs = (known.Dlcs ?? []).Select(d => (d.Dlc.OfferId, d.Dlc.Name, dir is not null && d.InstalledNow(dir))).ToList();
        if (dir is not null && profile.Id == KnownGames.Bf3.Alias) dlcs = WithBf3Packs(dlcs, Bf3Packs(dir));
        return Build(owned.Select(g => (g.Key, g.Value)), dir is not null, dlcs, version);
    }

    public static IReadOnlyList<BattlelogOffer> Build(IEnumerable<(string Offer, GameProfile Game)> owned, bool installed,
        IEnumerable<(string OfferId, string Name, bool Installed)> dlcs, string version = FallbackVersion)
    {
        var offers = new List<BattlelogOffer>();
        foreach (var (offer, game) in owned.OrderBy(g => g.Offer, StringComparer.OrdinalIgnoreCase))
        {
            offers.Add(new BattlelogOffer(offer, game.DisplayName, BaseGame: true, installed, game.ContentId, version));
            offers.Add(new BattlelogOffer(offer + Subscription, game.DisplayName, BaseGame: true, installed, game.ContentId, version));
        }
        foreach (var (offerId, name, dlcInstalled) in dlcs) offers.Add(new BattlelogOffer(offerId, name, BaseGame: false, installed && dlcInstalled));
        return offers;
    }

    internal static IReadOnlySet<int> Bf3Packs(string installDir)
    {
        var packs = new HashSet<int>(BaseGameMaps.Packs(installDir));
        if (Directory.Exists(HostPath.Combine(installDir, $"Update/Xpack{BackToKarkand}"))) packs.Add(BackToKarkand);
        return packs;
    }

    internal static List<(string OfferId, string Name, bool Installed)> WithBf3Packs(
        IEnumerable<(string OfferId, string Name, bool Installed)> dlcs, IReadOnlySet<int> packs)
    {
        var all = dlcs.ToList();
        foreach (var (pack, offer) in Bf3PackOffers)
            if (packs.Contains(pack) && !all.Any(d => d.OfferId.Equals(offer, StringComparison.OrdinalIgnoreCase)))
                all.Add((offer, MapNames.PackName(KnownGames.Bf3.Alias, pack), true));
        return all;
    }

    private (string? Dir, string Version) Install(GameProfile profile)
    {
        if (_installs.TryGetValue(profile.Id, out var known) && DateTime.UtcNow - known.At < InstallKeep) return (known.Dir, known.Version);
        string? dir;
        using (tools.Wine.ForGame(profile.Id)) dir = tools.Locator.Locate(profile, null)?.InstallDir;
        var version = dir is null ? FallbackVersion : Version(dir);
        _installs[profile.Id] = (dir, version, DateTime.UtcNow);
        return (dir, version);
    }

    internal static string Version(string installDir)
    {
        var version = InstalledBuild.Read(installDir).Version ?? InstallerManifest.Load(installDir)?.GameVersion;
        return version is { Length: > 0 } v && v.Contains('.', StringComparison.Ordinal) ? v : FallbackVersion;
    }

    private Task Load(GameProfile profile, string? dir) =>
        _loading.GetOrAdd(profile.Id, _ => new Lazy<Task>(() => LoadDlcsAsync(profile, dir))).Value;

    private async Task LoadDlcsAsync(GameProfile profile, string? dir)
    {
        await Task.Yield();
        try
        {
            using var sal = await session.CreateSalAsync().ConfigureAwait(false);
            if (sal is null) return;
            using var wine = tools.Wine.ForGame(profile.Id);
            var dlcs = await LibraryService.FindDlcsAsync(sal, profile, dir ?? "").ConfigureAwait(false);
            _dlcs[profile.Id] = (dlcs, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or TaskCanceledException or IOException) { }
        finally { _loading.TryRemove(profile.Id, out _); }
    }
}
