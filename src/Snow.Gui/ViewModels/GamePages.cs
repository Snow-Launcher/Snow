using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class GamePages(AppHost host, AppUi ui, GuiReporter reporter, ISettingsStore settings, LaunchProfiles profiles,
    LibraryService library, ServerListCache servers, GameMove move, GameUninstall uninstall, DlcCache dlcs, JoinStatusViewModel join, MapDlcCheck mapCheck, AppNavigation navigation, ServerPasswords passwords, Snow.Core.Platform.WineSetup wineSetup,
    BattleReportCache reports, MapArtStore maps, PrefixSwitchQuestion prefixSwitch, GameFolderAccess folderAccess)
{
    public GameViewModel Create(GameTileViewModel tile, Action back) =>
        new(tile, back, host, ui, reporter, settings, profiles, library, servers, move, uninstall, dlcs, join, mapCheck, navigation, passwords, reports, maps, folderAccess)
        {
            Wine = Snow.Core.Platform.Wine.IsNeeded && tile.Profile is { } p ? new WineSetupViewModel(wineSetup, ui, reporter, p.Id, prefixSwitch) : null,
        };
}
