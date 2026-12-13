using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Snow.App;
using Snow.Gui.Services;
using Snow.Gui.ViewModels;
using Snow.Gui.Views;

namespace Snow.Gui;

public partial class App : Application
{
    public static ServiceProvider Services { get; } = new ServiceCollection().AddSnow()
        .AddSingleton<AppUi>()
        .AddSingleton(_ => new Snow.Core.Platform.WineSetup())
        .AddSingleton(_ => new SnowLog(Snow.Core.Platform.DetachedStart.LogFolder))
        .AddSingleton<GuiReporter>()
        .AddSingleton<GameOwners>()
        .AddSingleton<EaStubQuestion>()
        .AddSingleton<GameFolderQuestion>()
        .AddSingleton<AppHost>()
        .AddSingleton<ServerListCache>()
        .AddSingleton<DlcCache>()
        .AddSingleton<EaPlayCatalogCache>()
        .AddSingleton<MapDlcCheck>()
        .AddSingleton(_ => Snow.Core.Battlelog.ServerPasswordStore.CreateDefault())
        .AddSingleton<ServerPasswords>()
        .AddSingleton<PlayerBlocking>()
        .AddSingleton<PlayerRequests>()
        .AddSingleton<AppNavigation>()
        .AddSingleton<AvatarStore>()
        .AddSingleton<MapArtStore>()
        .AddSingleton<BattleReportCache>()
        .AddSingleton<ReportsViewModel>()
        .AddSingleton<GameCoverStore>()
        .AddSingleton<PlayerViewModel>()
        .AddSingleton<LogsViewModel>()
        .AddSingleton<ToastFeed>()
        .AddSingleton<RankIconStore>()
        .AddSingleton<JoinStatusViewModel>()
        .AddSingleton<SnowLinkHandler>()
        .AddSingleton<InstallQuestion>()
        .AddSingleton<PrefixSwitchQuestion>()
        .AddSingleton<GamePages>()
        .AddSingleton<LibraryViewModel>()
        .AddSingleton<DownloadsViewModel>()
        .AddSingleton<SnowUpdatesViewModel>()
        .AddSingleton<SettingsViewModel>()
        .AddSingleton<ServersViewModel>()
        .AddSingleton<FriendsViewModel>()
        .AddSingleton<ChatViewModel>()
        .AddSingleton<NotificationsViewModel>()
        .AddSingleton<MainViewModel>()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    public static ThemeVariant Theme(Appearance look) => look switch
    {
        Appearance.Light => ThemeVariant.Light,
        Appearance.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public override void Initialize()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        AvaloniaXamlLoader.Load(this);
    }

    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private bool _quitting;
    private bool _opened;
    private bool _restarting;
    private Avalonia.Threading.DispatcherTimer? _restartWhenIdle;

    public override void OnFrameworkInitializationCompleted()
    {
        RequestedThemeVariant = Theme(Services.GetRequiredService<ISettingsStore>().Load().Appearance);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            var reporter = Services.GetRequiredService<GuiReporter>();
            UiTask.Failed += ex => reporter.Warn($"Something went wrong: {ex.Message}");
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Console.Error.WriteLine($"Snow: unobserved task failure: {e.Exception}");
                Snow.App.ErrorLog.Write("unobserved task failure", e.Exception);
                e.SetObserved();
            };
            var session = Services.GetRequiredService<SnowSession>();
            Links.Token = session.GetAccessTokenAsync;
            session.Battlelog.Noted += reporter.Background.Info;
            var main = Services.GetRequiredService<MainViewModel>();
            _window = new MainWindow { DataContext = main };
            _window.Closing += (_, e) =>
            {
                if (_quitting || e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;
                e.Cancel = true;
                _window.Hide();
            };
            if (!Program.StartInTray)
            {
                desktop.MainWindow = _window;
                _opened = true;
            }
            Services.GetRequiredService<AppHost>().SnowUpdated += RestartWhenIdle;
            CreateTrayIcon();
            Services.GetRequiredService<AppUi>().ShowWindow = ShowWindow;
            Services.GetRequiredService<GameFolderAccess>().Ask = Services.GetRequiredService<GameFolderQuestion>().AskAsync;
            var links = Services.GetRequiredService<SnowLinkHandler>();
            if (Program.Instance is { } instance)
            {
                instance.ShowRequested += () => Avalonia.Threading.Dispatcher.UIThread.Post(ShowWindow);
                instance.LinkRequested += link => Avalonia.Threading.Dispatcher.UIThread.Post(() => UiTask.Run(OpenLinkAsync(links, link)));
            }
            UiTask.Run(StartAsync(main, links));
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(MainViewModel main, SnowLinkHandler links)
    {
        await main.LoadAsync();
        if (Snow.App.AppInstall.Needed(Environment.ProcessPath))
            await Task.Run(() => Snow.App.AppInstall.InstallAsync(Environment.ProcessPath!, Services.GetRequiredService<GuiReporter>()));
        else Snow.App.AppInstall.EnsureOnPath(Services.GetRequiredService<GuiReporter>());
        Snow.App.Autostart.ApplyDefault(Services.GetRequiredService<ISettingsStore>(), AppPath);
        if (Program.StartLink is { } startLink) await OpenLinkAsync(links, startLink);
        if (Services.GetRequiredService<ISettingsStore>().Load().Discord) UiTask.Run(Task.Run(RegisterDiscordJoinsAsync));
    }

    public static string? AppPath => File.Exists(Snow.App.SelfUpdate.InstalledAppPath) ? Snow.App.SelfUpdate.InstalledAppPath : Environment.ProcessPath;

    private static async Task RegisterDiscordJoinsAsync()
    {
        if (AppPath is not { } app) return;
        try { await Snow.App.DiscordJoins.RegisterAsync(app); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or System.Security.SecurityException or System.Text.Json.JsonException) { }
    }

    private async Task OpenLinkAsync(SnowLinkHandler links, string link)
    {
        if (RestartsFirst && await RestartAsync(link: link)) return;
        if (!Program.IsLaunchLink(link)) ShowWindow();
        await links.OpenAsync(link);
    }

    private void CreateTrayIcon()
    {
        var open = new NativeMenuItem("Open Snow");
        open.Click += (_, _) => ShowWindow();
        var commandLine = new NativeMenuItem("Command line");
        commandLine.Click += (_, _) => { if (CommandLineWindow.Open() is { } problem) Services.GetRequiredService<GuiReporter>().Warn(problem); };
        var quit = new NativeMenuItem("Quit Snow");
        quit.Click += (_, _) => UiTask.Run(QuitAsync());
        var tray = new TrayIcon
        {
            Icon = TrayIconImage(),
            ToolTipText = "Snow",
            Menu = new NativeMenu { Items = { open, commandLine, new NativeMenuItemSeparator(), quit } },
        };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, new TrayIcons { tray });
    }

    private static WindowIcon TrayIconImage()
    {
        using var ico = Avalonia.Platform.AssetLoader.Open(new Uri("avares://snow-app/Assets/logo.ico"));
        using var copy = new MemoryStream();
        ico.CopyTo(copy);
        var bytes = copy.ToArray();
        var wanted = OperatingSystem.IsWindows() ? Math.Max(16, GetSystemMetrics(SmCxSmIcon)) : 32;
        var count = BitConverter.ToUInt16(bytes, 4);
        var frames = Enumerable.Range(0, count).Select(i => 6 + 16 * i)
            .Select(e => (Size: bytes[e] == 0 ? 256 : bytes[e], Length: BitConverter.ToInt32(bytes, e + 8), Offset: BitConverter.ToInt32(bytes, e + 12)))
            .OrderBy(f => f.Size).ToList();
        var frame = frames.FirstOrDefault(f => f.Size >= wanted);
        if (frame == default) frame = frames.Last();
        return new WindowIcon(new MemoryStream(bytes, frame.Offset, frame.Length));
    }

    private const int SmCxSmIcon = 49;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    public void ShowWindow()
    {
        if (_window is null || _desktop is null || _restarting) return;
        if (RestartsFirst) UiTask.Run(RestartOrShowAsync());
        else ShowNow();
    }

    private static bool Idle => Services.GetRequiredService<AppHost>().Idle && !Services.GetRequiredService<JoinStatusViewModel>().IsJoining;

    private bool RestartsFirst => _window is { IsVisible: false } && Program.File.Replaced && (!_opened || Idle);

    private async Task RestartOrShowAsync()
    {
        if (!await RestartAsync()) ShowNow();
    }

    private void RestartWhenIdle()
    {
        if (_restartWhenIdle is not null) return;
        _restartWhenIdle = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _restartWhenIdle.Tick += (_, _) =>
        {
            if (_window is { IsVisible: false } && Program.File.Replaced && Idle) UiTask.Run(RestartAsync(tray: true));
        };
        _restartWhenIdle.Start();
    }

    private void ShowNow()
    {
        if (_window is null || _desktop is null) return;
        _opened = true;
        _desktop.MainWindow ??= _window;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public async Task<bool> RestartAsync(bool tray = false, string? link = null)
    {
        if (_restarting || _quitting) return true;
        var installed = SelfUpdate.InstalledAppPath;
        var exe = !Program.File.Replaced && File.Exists(installed) ? installed : Environment.ProcessPath;
        if (exe is null) return false;
        var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
        start.ArgumentList.Add(Program.AfterArgument);
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        if (tray) start.ArgumentList.Add("--tray");
        if (link is not null) start.ArgumentList.Add(link);
        try { System.Diagnostics.Process.Start(start)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception)
        {
            _restartWhenIdle?.Stop();
            return false;
        }
        _restarting = true;
        await QuitAsync();
        return true;
    }

    public static bool QuitFromSignal()
    {
        if (Current is not App { _desktop: not null } app) return false;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => UiTask.Run(app.QuitAsync()));
        return true;
    }

    public static void StopAfterSystemShutdown()
    {
        if (Current is not App { _quitting: false }) return;
        try { Task.Run(() => Services.GetRequiredService<AppHost>().DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException ex) { Snow.App.ErrorLog.Write("stopping at system shutdown failed", ex); }
    }

    private async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _window?.Hide();
        TrayIcon.GetIcons(this)?.ToList().ForEach(t => t.IsVisible = false);
        try { await Services.GetRequiredService<AppHost>().DisposeAsync(); }
        finally { _desktop?.Shutdown(); }
    }
}
