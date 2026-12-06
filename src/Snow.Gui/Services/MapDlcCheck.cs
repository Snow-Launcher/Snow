using System.Text.RegularExpressions;
using Snow.App;
using Snow.Core.Game;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed partial class MapDlcCheck(GameResolver resolver, InstallLocator locator, DlcCache dlcs, ServerListCache servers, AppUi ui, AppHost host, GameOwners owners)
{
    public async Task<bool> ConfirmAsync(string game, string serverGuid, string? map = null, string? mapLabel = null, CancellationToken cancellationToken = default)
    {
        if (map is null && await servers.FindAsync(game, serverGuid, TimeSpan.FromMinutes(1)) is { } listed) (map, mapLabel) = (listed.Map, listed.MapLabel);
        cancellationToken.ThrowIfCancellationRequested();
        if (map is null || MapNames.PackOf(map) is not { } pack) return true;
        var gameId = game == "vu" ? "bf3" : game;
        var mapName = mapLabel ?? map;

        GameProfile? profile;
        try { profile = await resolver.ResolveAsync(gameId, null, cancellationToken); }
        catch (Exception ex) when (IsFailure(ex, cancellationToken)) { return await AskUncheckedAsync(mapName, KnownPackName(gameId, pack), ex.Message); }
        if (profile is null || locator.Locate(profile, null) is not { } install) return true;
        if (!await owners.EnsureAsync(profile, game)) return false;

        var packFolder = Path.Combine(install.InstallDir, "Update", $"Xpack{pack}");
        var (list, listError) = await DlcListAsync(profile, install.InstallDir, cancellationToken);
        if (list is null)
            return Directory.Exists(packFolder) || await AskUncheckedAsync(mapName, KnownPackName(gameId, pack), listError);

        var folder = $"Update\\Xpack{pack}\\";
        var dlc = list.FirstOrDefault(d => d.CheckFile.Replace('/', '\\').StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        if (dlc is null)
        {
            if (Directory.Exists(packFolder)) return true;
        }
        else if (dlc.InstalledNow(install.InstallDir)) return true;

        var packName = dlc is not null ? Clean(dlc.Dlc.Name) : KnownPackName(gameId, pack);
        var gameName = game == "vu" ? "Venice Unleashed" : LibraryViewModel.CleanName(profile.DisplayName);
        if (dlc is null)
            return await ui.AskAsync($"{mapName} needs {packName}", $"This server plays {mapName}, a map from {packName}, which you don't have. {gameName} crashes when it loads a map it doesn't have.",
                new DialogChoice("Cancel", Primary: true), new DialogChoice("Join anyway")) == "Join anyway";

        var answer = await ui.AskAsync($"{mapName} needs {packName}", $"This server plays {mapName}, a map from {packName}, which isn't installed. {gameName} crashes when it loads a map it doesn't have.",
            new DialogChoice("Cancel"), new DialogChoice("Join anyway"), new DialogChoice($"Install {packName}", Primary: true));
        if (answer == $"Install {packName}")
            host.Queue(new DownloadJob { Kind = JobKind.Dlc, Game = profile.Id, Label = $"{LibraryViewModel.CleanName(profile.DisplayName)}: {packName}", Filter = dlc.Dlc.Name });
        return answer == "Join anyway";
    }

    public async Task<IReadOnlySet<int>?> OwnedPacksAsync(string game, bool askEa, CancellationToken cancellationToken = default)
    {
        var gameId = game == "vu" ? "bf3" : game;
        GameProfile? profile;
        try { profile = await resolver.ResolveAsync(gameId, null, cancellationToken); }
        catch (Exception ex) when (IsFailure(ex, cancellationToken)) { return null; }
        if (profile is null || locator.Locate(profile, null) is not { } install) return null;
        var list = dlcs.Kept(profile, install.InstallDir);
        if (list is null && askEa)
        {
            try { list = await dlcs.AskAsync(profile, install.InstallDir).WaitAsync(cancellationToken); }
            catch (Exception ex) when (IsFailure(ex, cancellationToken)) { return null; }
        }
        if (list is null) return null;
        return await Task.Run(() => OwnedPacks(install.InstallDir, list), cancellationToken);
    }

    private static HashSet<int> OwnedPacks(string installDir, IReadOnlyList<DlcStatus> list)
    {
        var owned = new HashSet<int>();
        var listed = new HashSet<int>();
        foreach (var dlc in list)
        {
            if (PackFolderOf(dlc.CheckFile) is not { } pack) continue;
            listed.Add(pack);
            if (dlc.InstalledNow(installDir)) owned.Add(pack);
        }
        var update = Path.Combine(installDir, "Update");
        if (Directory.Exists(update))
            foreach (var folder in Directory.EnumerateDirectories(update, "Xpack*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }))
                if (int.TryParse(Path.GetFileName(folder)["Xpack".Length..], out var pack) && !listed.Contains(pack)) owned.Add(pack);
        return owned;
    }

    private static int? PackFolderOf(string checkFile)
    {
        var path = checkFile.Replace('/', '\\');
        const string prefix = "Update\\Xpack";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var end = path.IndexOf('\\', prefix.Length);
        return end > prefix.Length && int.TryParse(path[prefix.Length..end], out var pack) ? pack : null;
    }

    private async Task<(IReadOnlyList<DlcStatus>? List, string Error)> DlcListAsync(GameProfile profile, string installDir, CancellationToken cancellationToken)
    {
        if (dlcs.Kept(profile, installDir) is { } kept) return (kept, "");
        try { return (await dlcs.AskAsync(profile, installDir).WaitAsync(cancellationToken), ""); }
        catch (Exception ex) when (IsFailure(ex, cancellationToken)) { return (null, ex.Message); }
    }

    private static bool IsFailure(Exception ex, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or UnauthorizedAccessException;

    private async Task<bool> AskUncheckedAsync(string mapName, string packName, string reason) =>
        await ui.AskAsync($"Couldn't check for {packName}", $"This server plays {mapName}, a map from {packName}. Snow couldn't check whether you have it ({reason}). The game crashes when it loads a map it doesn't have.",
            new DialogChoice("Cancel", Primary: true), new DialogChoice("Join anyway")) == "Join anyway";

    private static string KnownPackName(string gameId, int pack) => MapNames.PackName(gameId, pack);

    private static string Clean(string name) =>
        Regex.Replace(name.Replace("™", "").Replace("®", ""), @"^Battlefield\s*(\d|Hardline)?\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
}
