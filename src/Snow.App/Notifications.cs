using System.Diagnostics;

namespace Snow.App;

public enum NotificationKind { Updates, Downloads, Friends, Messages, Kicks }

public sealed class Notifications(ISettingsStore settingsStore)
{
    public bool Enabled(NotificationKind kind)
    {
        var settings = settingsStore.Load();
        return settings.Notifications && !settings.NotificationsOff.Contains(Name(kind), StringComparer.OrdinalIgnoreCase);
    }

    public static string Name(NotificationKind kind) => kind.ToString().ToLowerInvariant();

    public static NotificationKind? Parse(string text) =>
        Enum.TryParse<NotificationKind>(text, ignoreCase: true, out var kind) ? kind
        : text.Equals("friend", StringComparison.OrdinalIgnoreCase) ? NotificationKind.Friends
        : text.Equals("message", StringComparison.OrdinalIgnoreCase) ? NotificationKind.Messages
        : text.Equals("kick", StringComparison.OrdinalIgnoreCase) ? NotificationKind.Kicks
        : text.Equals("update", StringComparison.OrdinalIgnoreCase) ? NotificationKind.Updates
        : text.Equals("download", StringComparison.OrdinalIgnoreCase) ? NotificationKind.Downloads
        : null;

    public string? Set(NotificationKind? kind, bool on)
    {
        settingsStore.Update(settings =>
        {
            if (kind is not { } k) return settings with { Notifications = on };
            var off = new List<string>(settings.NotificationsOff.Where(n => !n.Equals(Name(k), StringComparison.OrdinalIgnoreCase)));
            if (!on) off.Add(Name(k));
            return settings with { NotificationsOff = off, Notifications = settings.Notifications || on };
        });
        return on ? CheckDesktop() : null;
    }

    public event Action<NotificationKind, string, string, string?>? Shown;

    public Func<bool>? ShownInApp { get; set; }

    public event Action<string>? DesktopUnavailable;

    private readonly object _desktopGate = new();
    private bool _desktopChecked;
    private string? _desktopProblem;

    public string? DesktopProblem
    {
        get { lock (_desktopGate) return _desktopProblem; }
    }

    public string? CheckDesktop()
    {
        lock (_desktopGate)
        {
            if (_desktopChecked) return _desktopProblem;
            _desktopChecked = true;
        }
        if (ProbeDesktop() is { } problem) MarkUnavailable(problem);
        return DesktopProblem;
    }

    public void Show(NotificationKind kind, string title, string body, string? subject = null)
    {
        Shown?.Invoke(kind, title, body, subject);
        if (!Enabled(kind) || ShownInApp?.Invoke() == true) return;
        if (ShowOnDesktop(title, body) is { } problem) MarkUnavailable(problem);
    }

    internal static string Printable(string text)
    {
        var kept = new System.Text.StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value is '\t' or '\n' or '\r' or >= 0x20 && rune.Value is not (0xFFFE or 0xFFFF)) kept.Append(rune.ToString());
        return kept.ToString();
    }

    internal static string WithoutMarkup(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    internal static string NotifySendBody(string markup) => markup.Replace("\\", "\\\\");

    internal static string GVariantText(string text) => $"'{text.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\r", "").Replace("\n", "\\n")}'";

    private static string? ShowOnDesktop(string title, string body)
    {
        (title, body) = (Printable(title), Printable(body));
        try
        {
            if (OperatingSystem.IsWindows()) return Toast(title, body) ? null : WindowsProblem;
            var icon = IconFile() ?? "applications-games";
            body = WithoutMarkup(body);
            if (Run("notify-send", "-a", "Snow", "-i", icon, "--", title, NotifySendBody(body))) return null;
            if (Run("gdbus", "call", "--session", "--dest", NotifyService, "--object-path", NotifyPath,
                    "--method", NotifyService + ".Notify", "Snow", "0", icon, GVariantText(title), GVariantText(body), "[]", "{}", "int32 -1"))
                return null;
            return LinuxProblem;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return $"Desktop notifications failed ({ex.Message}); they only appear in Snow's list.";
        }
    }

    private const string NotifyService = "org.freedesktop.Notifications";
    private const string NotifyPath = "/org/freedesktop/Notifications";
    private const string LinuxProblem =
        "No desktop notification service answered (notify-send and D-Bus org.freedesktop.Notifications); notifications only appear in Snow's list.";
    private const string WindowsProblem = "Windows didn't show the notification; notifications only appear in Snow's list.";

    private static string? ProbeDesktop()
    {
        if (OperatingSystem.IsWindows()) return null;
        if (Run("gdbus", "call", "--session", "--dest", NotifyService, "--object-path", NotifyPath,
                "--method", NotifyService + ".GetServerInformation"))
            return null;
        var cannotAskDbus = !OnPath("gdbus");
        return cannotAskDbus && OnPath("notify-send") ? null : LinuxProblem;
    }

    private static bool OnPath(string file) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, file)));

    private void MarkUnavailable(string problem)
    {
        lock (_desktopGate)
        {
            _desktopChecked = true;
            if (_desktopProblem is not null) return;
            _desktopProblem = problem;
        }
        DesktopUnavailable?.Invoke(problem);
    }

    private static string? IconFile()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "snow.png");
        if (File.Exists(file)) return file;
        try
        {
            using var logo = typeof(Notifications).Assembly.GetManifestResourceStream("Snow.App.logo.png");
            if (logo is null) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var output = File.Create(file);
            logo.CopyTo(output);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start);
            if (p is null) return false;
            if (!p.WaitForExit(5000)) { p.Kill(); return false; }
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private const string PowerShellAppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool Toast(string title, string body)
    {
        const string script = """
            $ErrorActionPreference='Stop'
            [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType=WindowsRuntime]
            [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType=WindowsRuntime]
            $t=[Security.SecurityElement]::Escape($env:SNOW_TOAST_TITLE); $b=[Security.SecurityElement]::Escape($env:SNOW_TOAST_BODY)
            $x=New-Object Windows.Data.Xml.Dom.XmlDocument
            $x.LoadXml("<toast><visual><binding template='ToastGeneric'><text>$t</text><text>$b</text></binding></visual></toast>")
            $app=$env:SNOW_TOAST_APP
            [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($app).Show([Windows.UI.Notifications.ToastNotification]::new($x))
            """;
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) start.ArgumentList.Add(a);
        start.Environment["SNOW_TOAST_TITLE"] = title;
        start.Environment["SNOW_TOAST_BODY"] = body;
        start.Environment["SNOW_TOAST_APP"] = WindowsAppId.Register() || MenuEntry.HasAppId ? WindowsAppId.Id : PowerShellAppId;
        using var p = Process.Start(start);
        if (p is null) return false;
        if (!p.WaitForExit(10000)) { p.Kill(); return false; }
        return p.ExitCode == 0;
    }
}

public sealed class FriendPlayingWatch
{
    public static readonly TimeSpan Break = TimeSpan.FromHours(1);
    public static readonly TimeSpan Repeat = TimeSpan.FromHours(3);

    private readonly Dictionary<string, bool> _playing = new();
    private readonly Dictionary<string, DateTimeOffset> _lastPlaying = new();
    private readonly Dictionary<string, DateTimeOffset> _told = new();
    private readonly object _gate = new();

    public DateTimeOffset QuietUntil { get; set; } = DateTimeOffset.MaxValue;

    public string? Started(string pd, string? game, DateTimeOffset now)
    {
        lock (_gate)
        {
            var playing = !string.IsNullOrEmpty(game);
            var known = _playing.TryGetValue(pd, out var before);
            _playing[pd] = playing;
            var playedRecently = _lastPlaying.TryGetValue(pd, out var lastPlaying) && now - lastPlaying < Break;
            if (playing) _lastPlaying[pd] = now;
            if (!playing || !known || before || now < QuietUntil || playedRecently) return null;
            if (_told.TryGetValue(pd, out var last) && now - last < Repeat) return null;
            _told[pd] = now;
            return game;
        }
    }
}
