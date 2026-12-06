using Snow.Gui.ViewModels;
using System.Diagnostics;
using Snow.Core.Battlelog;

namespace Snow.Gui.Services;

public static class Links
{
    public static Func<CancellationToken, Task<string?>>? Token { get; set; }

    public static void Open(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        try
        {
            if (uri.Host.Equals("battlelog.battlefield.com", StringComparison.OrdinalIgnoreCase))
            {
                if (Token is { } token) UiTask.Run(OpenBattlelogAsync(url, token));
                else BattlelogBrowser.Open(url);
            }
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    public static async Task<string?> OpenBattlelogAsync(string section)
    {
        try
        {
            if (Token is null || await Token(CancellationToken.None) is not { } token)
            {
                BattlelogBrowser.Open($"https://battlelog.battlefield.com/{section}/");
                return "not signed in to EA, so Battlelog opened signed out.";
            }
            BattlelogBrowser.Open(await BattlelogSession.BrowserSignInUrlAsync(token, section, CancellationToken.None));
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException
                                       or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    private static async Task OpenBattlelogAsync(string url, Func<CancellationToken, Task<string?>> token)
    {
        try { await BattlelogBrowser.OpenSignedInAsync(url, token); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or TaskCanceledException) { }
    }
}
