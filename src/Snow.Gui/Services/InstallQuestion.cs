using Snow.App;
using Snow.Core.Game;
using Snow.Core.Platform;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class InstallQuestion(LibraryService library, AppUi ui, InstallLocator locator, IWineEnvironment wine, ISettingsStore settings, WineSetup wineSetup)
{
    public async Task<DownloadJob?> AskAsync(GameProfile profile, DownloadJob install)
    {
        string folder;
        using (wine.ForGame(profile.Id)) folder = locator.DefaultDirectory(profile, settings.Load().GamesDir);
        var copy = locator.FindCopy(profile)?.InstallDir;
        var name = LibraryViewModel.CleanName(profile.DisplayName);
        var dialog = new InstallDialogViewModel(name, profile.Id, folder, ui, wine.IsNeeded ? wineSetup : null, copy);
        UiTask.Run(ShowDlcsAsync(profile, dialog));
        if (!await ui.AskInstallAsync(dialog)) return null;

        if (dialog.RememberParent)
        {
            settings.Update(s => s with { GamesDir = dialog.Parent });
            UiTask.Run(AppHost.SettingsChangedAsync());
        }
        var job = dialog.FolderChanged ? install with { Dir = dialog.Folder } : install;
        return dialog.AddDlcs ? job with { WithDlcs = true, Label = job.Label + " and DLCs" } : job;
    }

    private async Task ShowDlcsAsync(GameProfile profile, InstallDialogViewModel dialog)
    {
        try
        {
            var dlcs = await Task.Run(() => library.OwnedDlcNamesAsync(profile));
            dialog.ShowDlcs(dlcs.Select(LibraryViewModel.CleanName).ToList());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSignedInException
                                       or Snow.Content.Library.SalGraphQlException or System.Text.Json.JsonException)
        {
        }
    }
}
