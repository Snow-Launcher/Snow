using System.Runtime.Versioning;
using Snow.Core.Platform;

namespace Snow.Core.Auth;

public static class QrcScheme
{
    public const string Scheme = "qrc";

    public static bool IsCallback(string arg) =>
        arg.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase);

    public static SchemeRegistration Register(string exePath)
    {
        if (OperatingSystem.IsWindows())
        {
            RegisterWindows(exePath);
        }
        else if (OperatingSystem.IsLinux())
        {
            return RegisterLinux(exePath);
        }
        return SchemeRegistration.Done(Scheme);
    }

    public static bool Unregister()
    {
        if (OperatingSystem.IsWindows())
        {
            using var classes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
            using var command = classes?.OpenSubKey($@"{Scheme}\shell\open\command");
            if (command?.GetValue(null) is not string handler || !handler.Contains("snow", StringComparison.OrdinalIgnoreCase))
                return false;
            classes!.DeleteSubKeyTree(Scheme);
            return true;
        }
        return OperatingSystem.IsLinux() && LinuxUrlHandler.Remove("snow-qrc.desktop", Scheme);
    }

    public static async Task<string?> ForwardToLoopbackAsync(string qrcUrl, Uri localCallback, CancellationToken cancellationToken)
    {
        var queryIndex = qrcUrl.IndexOf('?');
        var query = queryIndex >= 0 ? qrcUrl[(queryIndex + 1)..] : string.Empty;
        var target = new UriBuilder(localCallback) { Query = query }.Uri;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await http.GetAsync(target, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? null
                : $"Snow's sign-in at {localCallback} answered HTTP {(int)response.StatusCode}; sign in again.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return $"Could not hand the sign-in to Snow at {localCallback} ({ex.Message}); is the sign-in still waiting? Sign in again.";
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows(string exePath)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
        key.SetValue(null, "URL:EA JUNO Login Protocol");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, $"\"{exePath}\" \"%1\"");
    }

    [SupportedOSPlatform("linux")]
    private static SchemeRegistration RegisterLinux(string exePath) =>
        LinuxUrlHandler.Register("snow-qrc.desktop", "Snow QRC Handler", exePath, Scheme);
}
