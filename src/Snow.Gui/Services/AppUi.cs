using System.Diagnostics;

namespace Snow.Gui.Services;

public sealed record DialogChoice(string Label, bool Primary = false, bool Danger = false);

public sealed class AppUi
{
    public Func<string, string, IReadOnlyList<DialogChoice>, Task<string?>>? Ask { get; set; }

    public Func<string, string, DialogInput, IReadOnlyList<DialogChoice>, Task<(string? Choice, string Text)>>? AskText { get; set; }

    public async Task<string?> AskTextAsync(string title, string text, DialogInput field, string confirm)
    {
        if (AskText is null) return null;
        var (choice, typed) = await AskText(title, text, field, new[] { new DialogChoice("Cancel"), new DialogChoice(confirm, Primary: true) });
        return choice == confirm ? typed : null;
    }

    public Action? ShowWindow { get; set; }

    public Func<ViewModels.CoopDialogViewModel, Task<ViewModels.CoopChoice?>>? AskCoop { get; set; }

    public Task<ViewModels.CoopChoice?> AskCoopAsync() =>
        AskCoop?.Invoke(new ViewModels.CoopDialogViewModel()) ?? Task.FromResult<ViewModels.CoopChoice?>(null);

    public Func<ViewModels.InstallDialogViewModel, Task<bool>>? AskInstall { get; set; }

    public Task<bool> AskInstallAsync(ViewModels.InstallDialogViewModel dialog) => AskInstall?.Invoke(dialog) ?? Task.FromResult(true);

    public Func<string, Task<string?>>? PickFolder { get; set; }

    public Func<string, Task<string?>>? PickFile { get; set; }

    public Func<string, Task>? Copy { get; set; }

    public Task CopyAsync(string text) => Copy?.Invoke(text) ?? Task.CompletedTask;

    public Task<string?> AskAsync(string title, string text, params DialogChoice[] choices) =>
        Ask?.Invoke(title, text, choices) ?? Task.FromResult<string?>(null);

    public Task<string?> PickFolderAsync(string title) => PickFolder?.Invoke(title) ?? Task.FromResult<string?>(null);

    public Task<string?> PickFileAsync(string title) => PickFile?.Invoke(title) ?? Task.FromResult<string?>(null);

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : "xdg-open") { UseShellExecute = false };
        start.ArgumentList.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        try { using var _ = Process.Start(start); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}

public sealed record DialogInput(string Placeholder, string Text = "", bool Secret = false);
