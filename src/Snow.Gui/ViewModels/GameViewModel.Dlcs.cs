using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class GameViewModel
{
    private async Task LoadDlcsAsync()
    {
        if (Profile is not { } p || Install is not { } install) return;
        if (await Task.Run(() => _dlcs.Kept(p, install.InstallDir)) is { } kept) ShowDlcs(kept);
        try { ShowDlcs(await _dlcs.AskAsync(p, install.InstallDir)); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException) { }
    }

    private void RecheckDlcs()
    {
        if (Install is not { } install) return;
        ShowDlcs(Dlcs.Select(r => r.Status.Refreshed(install.InstallDir)).ToList());
    }

    private void ShowDlcs(IReadOnlyList<DlcStatus> dlcs)
    {
        if (Profile is not { } p) return;
        {
            Dlcs.Clear();
            foreach (var d in dlcs)
            {
                var name = DlcName(d.Dlc.Name, Name);
                DlcRow? row = null;
                row = new DlcRow(d, name,
                    new Command(() => _host.Queue(new Snow.App.DownloadJob { Kind = JobKind.Dlc, Game = p.Id, Label = $"{Name}: {name}", Filter = d.Dlc.Name })),
                    new Command(() => UiTask.Run(UninstallDlcAsync(row!))));
                Dlcs.Add(row);
                UiTask.Run(LoadDlcPictureAsync(row));
            }
        }
        ApplyQueue();
    }

    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> _dlcPictures = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DlcPictureFiles = ["keyart-1x1.jpg", "cover.jpg", "keyart.jpg"];

    private static readonly HashSet<string> DlcArtAsked = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadDlcPictureAsync(DlcRow row)
    {
        if (row.Status.Dlc.GameSlug is not { Length: > 0 } slug) return;
        if (_dlcPictures.TryGetValue(slug, out var known)) { row.Picture = known; return; }
        var dir = Path.Combine(LibraryService.DefaultArtDirectory, slug);
        string? Existing() => DlcPictureFiles.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
        try
        {
            if (Existing() is null && DlcArtAsked.Add(slug))
                await Task.Run(() => _library.SaveArtAsync(new ArtTarget(row.Name, slug), LibraryService.DefaultArtDirectory, NullReporter.Instance));
            if (Existing() is not { } file) return;
            var picture = await Task.Run(() => { using var stream = File.OpenRead(file); return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 128); });
            _dlcPictures[slug] = picture;
            row.Picture = picture;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException
                                       or NotSignedInException or System.Text.Json.JsonException or ArgumentException) { }
    }

    private void ApplyQueue()
    {
        if (Profile is not { } p) return;
        var jobs = _host.Jobs.Where(j => j.Kind == JobKind.Dlc && string.Equals(j.Game, p.Id, StringComparison.OrdinalIgnoreCase) &&
                                         j.State is JobState.Queued or JobState.Running or JobState.Paused).ToList();
        foreach (var row in Dlcs)
            row.Job = jobs.LastOrDefault(j => j.Filter is { } f ? f == row.Status.Dlc.Name : !row.Installed);
        OnPropertyChanged(nameof(HasDlcs));
        OnPropertyChanged(nameof(HasMainContent));
        OnPropertyChanged(nameof(DlcSummary));
        OnPropertyChanged(nameof(HasMissingDlcs));
    }

    private bool IsOurDlcJob(Snow.App.DownloadJob job) =>
        job.Kind == JobKind.Dlc && Profile is { } p && string.Equals(job.Game, p.Id, StringComparison.OrdinalIgnoreCase);

    private void OnDownloadChanged(Snow.App.DownloadJob job)
    {
        if (IsOurDlcJob(job)) ApplyQueue();
        Avalonia.Threading.Dispatcher.UIThread.Post(PlayStateChanged);
    }

    private void OnDownloadRemoved(Snow.App.DownloadJob job)
    {
        if (IsOurLanguageJob(job)) Avalonia.Threading.Dispatcher.UIThread.Post(() => LanguageJobEnded(job));
        if (IsOurDlcJob(job)) RecheckDlcs();
        Avalonia.Threading.Dispatcher.UIThread.Post(PlayStateChanged);
    }

    private async Task UninstallDlcAsync(DlcRow row)
    {
        if (Install is not { } install || row.InQueue) return;
        var size = GameUninstall.DlcSize(row.Status);
        if (await _ui.AskAsync($"Uninstall {row.Name}?",
                row.Status.HasOldCopy
                    ? $"This deletes the old copy ({DiskSpace.Human(size)}). {Name} has newer files of this DLC itself, so you can still play it."
                    : $"This deletes its files ({DiskSpace.Human(size)}). {Name} and its other DLCs stay, and you can install it again any time.",
                new DialogChoice("Cancel"), new DialogChoice("Uninstall", Danger: true)) != "Uninstall") return;
        await Task.Run(() => GameUninstall.RemoveDlcAsync(install, row.Status, _folderAccess, _reporter));
        RecheckDlcs();
    }
}
