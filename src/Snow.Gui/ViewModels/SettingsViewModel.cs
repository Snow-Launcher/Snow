using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using Snow.App;
using Snow.Core.Auth;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public enum SettingsSection { General, Friends, Battlefield, Wine, Accounts }

public sealed record Choice(string? Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class ServerGameOption(string id, string name, string? note, Func<string, bool> get, Action<string, bool> set) : ObservableObject
{
    public string Name => name;
    public string? Note => note;
    public bool HasNote => note is not null;
    public bool On { get => get(id); set { set(id, value); OnPropertyChanged(); } }
}

public sealed record AccountRow(string Id, string Name, bool IsActive, bool TokenValid, Command Switch, Command SignIn, Command Remove)
{
    public AvatarView? Avatar { get; init; }

    public string? Membership { get; init; }
    public bool HasMembership => Membership is not null;

    public bool CanSwitch => !IsActive && TokenValid;

    public Command Pick => TokenValid ? Switch : SignIn;
    public bool Expired => !TokenValid;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public string State => IsActive ? "Active" : TokenValid ? "Signed in" : "Signed out: sign in again";
}

public sealed class SettingsViewModel : ObservableObject
{
    private static readonly string[] Locales =
    {
        "en_US", "en_GB", "de_DE", "fr_FR", "es_ES", "es_MX", "it_IT", "pl_PL", "pt_BR", "ru_RU",
        "nl_NL", "cs_CZ", "tr_TR", "ja_JP", "ko_KR", "zh_TW", "zh_CN", "ar_SA",
    };

    private readonly ISettingsStore _store;
    private readonly Notifications _notifications;
    private readonly AppHost _host;
    private readonly AppUi _ui;
    private readonly AccountStore _accounts;
    private readonly EaPlayMembership _eaPlay;
    private readonly GuiReporter _reporter;
    private readonly FriendsHub _friendsHub;
    private readonly AvatarStore _avatarStore;
    private readonly AccountSignIn _signIn;
    private readonly GameOwners _owners;
    private SettingsSection _section = SettingsSection.General;

    public SettingsViewModel(ISettingsStore store, Notifications notifications, AppHost host, AppUi ui, AccountStore accounts, GuiReporter reporter,
        FriendsHub friendsHub, AvatarStore avatarStore, AccountSignIn signIn, GameOwners owners, SnowUpdatesViewModel updates, Snow.Core.Platform.WineSetup wineSetup,
        EaPlayMembership eaPlay, PrefixSwitchQuestion prefixSwitch)
    {
        _eaPlay = eaPlay;
        Updates = updates;
        Wine = new WineSetupViewModel(wineSetup, ui, reporter, question: prefixSwitch);
        _owners = owners;
        _signIn = signIn;
        _friendsHub = friendsHub;
        _avatarStore = avatarStore;
        _store = store;
        _notifications = notifications;
        _notifications.DesktopUnavailable += _ => Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(NotificationProblem)));
        _host = host;
        _ui = ui;
        _accounts = accounts;
        _reporter = reporter;
        ShowCommand = new Command(p => { if (p is SettingsSection s) Section = s; });
        ChangeGamesDirCommand = new Command(() => UiTask.Run(ChangeGamesDirAsync()));
        ResetGamesDirCommand = new Command(() => Change(s => s with { GamesDir = null }, nameof(GamesDir), nameof(HasOwnGamesDir)));
        AddAccountCommand = new Command(() => UiTask.Run(SignInAsync(null)));
        BattlelogScoreboardCommand = new Command(() => Links.Open(SnowSettings.DefaultSiteOrigin + "/battlelog/"));
        CancelSignInCommand = new Command(() => _cancelSignIn?.Invoke());
        ClearCacheCommand = new Command(ClearCache);
        CommandLineCommand = new Command(() => { if (CommandLineWindow.Open() is { } problem) _reporter.Warn(problem); });
        Languages.Add(new Choice(null, $"Same as the system ({LanguageName(Snow.Core.Game.GameLanguage.SystemLocale())})"));
        foreach (var l in Locales) Languages.Add(new Choice(l, LanguageName(l)));
        foreach (var (id, name) in new[] { ("bf3", "Battlefield 3"), ("bf4", "Battlefield 4"), ("bfh", "Battlefield Hardline"), ("bf1", "Battlefield 1"), ("bfv", "Battlefield V"), ("vu", "Venice Unleashed") })
            ServerGames.Add(new ServerGameOption(id, name, id == "vu" && !Snow.Core.Game.VeniceUnleashed.IsInstalled ? "Not installed · free with Battlefield 3" : null,
                ServerGameOn, SetServerGame));
    }

    private SnowSettings S => _store.Load();

    public SettingsSection Section
    {
        get => _section;
        set
        {
            if (!Set(ref _section, value)) return;
            foreach (var n in new[] { nameof(IsGeneral), nameof(IsFriends), nameof(IsBattlefield), nameof(IsWine), nameof(IsAccounts) }) OnPropertyChanged(n);
            if (value == SettingsSection.Accounts) UiTask.Run(LoadAccountsAsync());
            if (value == SettingsSection.Wine) Wine.Rescan();
        }
    }

    public bool IsGeneral => Section == SettingsSection.General;
    public bool IsFriends => Section == SettingsSection.Friends;
    public bool IsBattlefield => Section == SettingsSection.Battlefield;
    public bool IsWine => Section == SettingsSection.Wine;
    public bool IsAccounts => Section == SettingsSection.Accounts;

    public WineSetupViewModel Wine { get; }
#pragma warning disable CA1822
    public bool ShowWine => Snow.Core.Platform.Wine.IsNeeded;
#pragma warning restore CA1822
    public Command ShowCommand { get; }

    public bool LookSystem { get => S.Appearance == Appearance.System; set { if (value) SetLook(Appearance.System); } }
    public bool LookLight { get => S.Appearance == Appearance.Light; set { if (value) SetLook(Appearance.Light); } }
    public bool LookDark { get => S.Appearance == Appearance.Dark; set { if (value) SetLook(Appearance.Dark); } }

    private void SetLook(Appearance look)
    {
        Change(s => s with { Appearance = look }, nameof(LookSystem), nameof(LookLight), nameof(LookDark));
        if (Application.Current is { } app) app.RequestedThemeVariant = App.Theme(look);
    }

    public Command ClearCacheCommand { get; }

    public Command CommandLineCommand { get; }

    private string? _cacheResult;

    public string CacheText => _cacheResult ??
        $"Game details, covers, avatars and the last update check, {SnowCache.Describe(SnowCache.Size())}. Snow fetches them again when it needs them. Sign-in, licenses and settings stay.";

    private void ClearCache()
    {
        var cleared = SnowCache.Clear();
        _cacheResult = cleared.Problems.Count == 0
            ? $"Cleared {cleared.Files} files ({SnowCache.Describe(cleared.Bytes)}). Snow fetches them again when it needs them."
            : $"Cleared {cleared.Files} files; {cleared.Problems.Count} couldn't be removed (in use?): {cleared.Problems[0]}";
        OnPropertyChanged(nameof(CacheText));
    }

    public string GamesDir => S.GamesDir ?? DefaultGamesDir;

    public static string DefaultGamesDir =>
        !Snow.Core.Platform.Wine.IsNeeded ? @"C:\Program Files\EA Games"
        : Snow.Core.Platform.GamesLayout.Current.GamesDir is { } dir ? WineSetupViewModel.ShortPath(dir)
        : "EA Games in Snow's Wine prefix";
    public bool HasOwnGamesDir => S.GamesDir is not null;
    public Command ChangeGamesDirCommand { get; }
    public Command ResetGamesDirCommand { get; }

    private async Task ChangeGamesDirAsync()
    {
        if (await _ui.PickFolderAsync("Install new games in") is { } dir)
            Change(s => s with { GamesDir = dir }, nameof(GamesDir), nameof(HasOwnGamesDir));
    }

    public ObservableCollection<Choice> Languages { get; } = new();

    public Choice? Language
    {
        get => Languages.FirstOrDefault(l => l.Value == S.Language) ?? Languages[0];
        set { if (value is not null) Change(s => s with { Language = value.Value }); }
    }

    public bool CloudSaves { get => S.CloudSaves; set => Change(s => s with { CloudSaves = value }); }

    public bool StartAtLogin
    {
        get => Autostart.IsEnabled;
        set
        {
            try
            {
                Autostart.Set(value, App.AppPath ?? "snow-app");
                Change(s => s with { StartAtLogin = value, StartAtLoginApplied = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _reporter.Warn($"Couldn't change starting at login: {ex.Message}"); }
        }
    }

    public bool UpdateCheck { get => S.UpdateCheck; set => Change(s => s with { UpdateCheck = value }, nameof(UpdateCheck), nameof(CanAutoUpdate)); }
    public bool CanAutoUpdate => S.UpdateCheck;
    public bool AutoUpdate { get => S.AutoUpdate; set => Change(s => s with { AutoUpdate = value }); }
    public SnowUpdatesViewModel Updates { get; }

    public bool SelfUpdate { get => S.SelfUpdate; set => Change(s => s with { SelfUpdate = value }); }

    public bool SteamLaunch { get => S.SteamLaunch; set => Change(s => s with { SteamLaunch = value }); }

    public bool NotificationsOn
    {
        get => S.Notifications;
        set
        {
            Change(s => s with { Notifications = value }, nameof(NotificationsOn), nameof(NotifyUpdates), nameof(NotifyDownloads), nameof(NotifyFriends), nameof(NotifyMessages), nameof(NotifyKicks), nameof(NotificationProblem));
            if (value) UiTask.Run(Task.Run(_notifications.CheckDesktop));
        }
    }

    public string? NotificationProblem => NotificationsOn ? _notifications.DesktopProblem : null;

    public bool NotifyUpdates { get => _notifications.Enabled(NotificationKind.Updates); set => SetNotify(NotificationKind.Updates, value); }
    public bool NotifyDownloads { get => _notifications.Enabled(NotificationKind.Downloads); set => SetNotify(NotificationKind.Downloads, value); }
    public bool NotifyFriends { get => _notifications.Enabled(NotificationKind.Friends); set => SetNotify(NotificationKind.Friends, value); }

    public bool MessagesFromFriendsOnly { get => S.MessagesFromFriendsOnly; set => Change(s => s with { MessagesFromFriendsOnly = value }, nameof(MessagesFromFriendsOnly)); }

    public bool NotifyMessages { get => _notifications.Enabled(NotificationKind.Messages); set => SetNotify(NotificationKind.Messages, value); }
    public bool NotifyKicks { get => _notifications.Enabled(NotificationKind.Kicks); set => SetNotify(NotificationKind.Kicks, value); }

    private void SetNotify(NotificationKind kind, bool on)
    {
        _notifications.Set(kind, on);
        UiTask.Run(AppHost.SettingsChangedAsync());
        OnPropertyChanged(nameof(NotificationsOn));
    }

    public bool PresenceOnline { get => S.Presence == PresenceMode.Online; set { if (value) SetPresence(PresenceMode.Online); } }
    public bool PresenceInvisible { get => S.Presence == PresenceMode.Invisible; set { if (value) SetPresence(PresenceMode.Invisible); } }
    public bool PresenceOff { get => S.Presence == PresenceMode.Off; set { if (value) SetPresence(PresenceMode.Off); } }
    public bool PresenceAway { get => S.Presence == PresenceMode.Away; set { if (value) SetPresence(PresenceMode.Away); } }

    private void SetPresence(PresenceMode mode)
    {
        Change(s => s with { Presence = mode }, nameof(PresenceOnline), nameof(PresenceInvisible), nameof(PresenceOff), nameof(PresenceAway));
        if (_host.Host is { } host) UiTask.Run(host.SetPresenceAsync(mode));
    }

    public bool ShareServer { get => S.ShareServer; set => Change(s => s with { ShareServer = value }); }
    public bool Discord { get => S.Discord; set => Change(s => s with { Discord = value }); }

    public bool Battlelog { get => S.Battlelog; set => Change(s => s with { Battlelog = value }); }
    public bool Gravatar
    {
        get => S.Gravatar;
        set { if (value != S.Gravatar) UiTask.Run(SetGravatarAsync(value)); }
    }

    private async Task SetGravatarAsync(bool on)
    {
        var systemReady = GravatarSetup.Ready;
        if (on != systemReady && !await SystemFixes.SetGravatarAsync(on))
        {
            if (!SystemFixes.CanAskForGravatar) _reporter.Warn(on ? "Turn it on from a terminal: snow gravatar on" : "Turn it off from a terminal: snow gravatar off");
            OnPropertyChanged(nameof(Gravatar));
            return;
        }
        Change(s => s with { Gravatar = on }, nameof(Gravatar));
        var running = _host.Host?.SetGravatarRelay(on) ?? false;
        _reporter.Info(on ? running ? "Battlelog profile pictures on." : "Battlelog profile pictures on: they show after Snow's next start." : "Battlelog profile pictures off.");
    }

#pragma warning disable CA1822
    public bool ShowPing => OperatingSystem.IsLinux();
    public bool ShowSteamLaunch => OperatingSystem.IsWindows();
    public bool PingWorks => SystemFixes.PingWorks;
#pragma warning restore CA1822
    public string PingStatus => PingWorks ? "Works" : "Blocked by the system";
    public string PingHint => PingWorks
        ? SystemFixes.PingIsOurs ? "Snow allowed pings without admin rights. Battlefield shows your ping to servers." : "Battlefield shows your ping to servers."
        : SystemFixes.CanAsk ? "Battlefield can't measure your ping to servers here. Fixing it asks for your password once."
        : "Battlefield can't measure your ping to servers here. Run in a terminal:\n" + SystemFixes.PingCommands;
    public bool CanFixPing => !PingWorks && SystemFixes.CanAsk;
    public bool CanUndoPing => PingWorks && SystemFixes.PingIsOurs && SystemFixes.CanAsk;
    public Command FixPingCommand => new(() => UiTask.Run(SetPingAsync(true)));
    public Command UndoPingCommand => new(() => UiTask.Run(SetPingAsync(false)));

    private async Task SetPingAsync(bool on)
    {
        if (await SystemFixes.SetPingAsync(on)) _reporter.Info(on ? "In-game ping fixed: restart a running game to see it." : "In-game ping setting taken out again.");
        foreach (var n in new[] { nameof(PingWorks), nameof(PingStatus), nameof(PingHint), nameof(CanFixPing), nameof(CanUndoPing) }) OnPropertyChanged(n);
    }

    public bool SidebarAutomatic { get => S.ServersInSidebar == ServersInSidebar.Automatic; set { if (value) SetSidebar(ServersInSidebar.Automatic); } }
    public bool SidebarShow { get => S.ServersInSidebar == ServersInSidebar.Show; set { if (value) SetSidebar(ServersInSidebar.Show); } }
    public bool SidebarHide { get => S.ServersInSidebar == ServersInSidebar.Hide; set { if (value) SetSidebar(ServersInSidebar.Hide); } }

    public event Action? SidebarChanged;

    public event Action? DebugChanged;

    public bool Debug { get => S.Debug; set { Change(s => s with { Debug = value }, nameof(Debug)); DebugChanged?.Invoke(); } }

    private void SetSidebar(ServersInSidebar mode)
    {
        Change(s => s with { ServersInSidebar = mode }, nameof(SidebarAutomatic), nameof(SidebarShow), nameof(SidebarHide));
        SidebarChanged?.Invoke();
    }

    public ObservableCollection<ServerGameOption> ServerGames { get; } = new();

    private bool ServerGameOn(string id) => S.ServerGames is not { } list || list.Contains(id);

    private void SetServerGame(string id, bool on)
    {
        var list = S.ServerGames ?? ServerBrowser.Games.ToList();
        list = list.Where(g => g != id).ToList();
        if (on) list.Add(id);
        Change(s => s with { ServerGames = list });
        SidebarChanged?.Invoke();
    }

    public ObservableCollection<AccountRow> Accounts { get; } = new();

    public ObservableCollection<AccountRow> OtherAccounts { get; } = new();
    public Command AddAccountCommand { get; }

    public Command BattlelogScoreboardCommand { get; }

    public async Task LoadAccountsAsync()
    {
        var list = await _accounts.ListAsync(CancellationToken.None);
        foreach (var problem in _accounts.Problems) _reporter.Warn(problem);
        foreach (var unreadable in list.Where(a => a.ReadError is not null)) _reporter.Warn(unreadable.ReadError!);
        var rows = new List<AccountRow>();
        foreach (var a in list)
            rows.Add(new AccountRow(a.Id, a.ReadError is null ? a.DisplayName ?? a.Id : $"{a.Id} (unreadable)", a.IsActive, a.TokenValid || a.Renewable,
                new Command(() => UiTask.Run(SwitchAsync(a.Id))),
                new Command(() => UiTask.Run(SignInAsync(a.Id))),
                new Command(() => UiTask.Run(RemoveAsync(a))))
            {
                Avatar = a.ReadError is null ? await AccountAvatarAsync(a) : null,
                Membership = a.ReadError is null && (a.TokenValid || a.Renewable) ? (await _eaPlay.GetAsync(a.Id))?.Describe() : null,
            });
        Accounts.Clear();
        foreach (var row in rows) Accounts.Add(row);
        OtherAccounts.Clear();
        foreach (var row in rows.Where(r => !r.IsActive)) OtherAccounts.Add(row);
    }

    private readonly Dictionary<string, AvatarView> _accountAvatars = new();

    private async Task<AvatarView?> AccountAvatarAsync(AccountSummary account)
    {
        var persona = (await _accounts.LoadAsync(account.Id, CancellationToken.None))?.PersonaId;
        if (persona is null) return null;
        if (_accountAvatars.TryGetValue(persona, out var known)) return known;
        var name = account.DisplayName ?? account.Id;
        var view = new AvatarView(_avatarStore, "account-" + persona, name, null, null, findEaUrl: async () =>
        {
            try { return (await Task.Run(() => _friendsHub.GetAccountPlayerAsync(account.Id)))?.AvatarUrl; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) { return null; }
        });
        _accountAvatars[persona] = view;
        return view;
    }

    public event Func<Task>? AccountChanged;

    public async Task<bool> SwitchAsync(string id)
    {
        if (id == _accounts.GetActiveId()) return true;
        if (_switching) return false;
        if (_owners.Starting && !_switchingForStart) { _reporter.Warn("A game is starting with this account. Switch once it runs."); return false; }
        var affected = _host.Sessions.Select(p => p.Game).Where(g => g.Id is not ("bf3" or "vu")).Select(g => g.DisplayName).ToList();
        if (affected.Count > 0 && await _ui.AskAsync("Switch accounts?",
                $"{string.Join(" and ", affected)} {(affected.Count == 1 ? "is" : "are")} running and will lose its connection to Snow: it signs in with the account that's active now.",
                new DialogChoice("Cancel"), new DialogChoice("Switch", Danger: true)) != "Switch") return false;
        _switching = true;
        try
        {
            _accounts.SetActiveId(id);
            await LoadAccountsAsync();
            if (AccountChanged is { } changed) await changed();
            return true;
        }
        finally { _switching = false; }
    }

    private bool _switching;
    private bool _switchingForStart;

    public async Task<bool> SwitchForStartAsync(string id)
    {
        _switchingForStart = true;
        try { return await SwitchAsync(id); }
        finally { _switchingForStart = false; }
    }

    private async Task RemoveAsync(AccountSummary account)
    {
        var name = account.DisplayName ?? account.Id;
        if (await _ui.AskAsync($"Sign out {name}?", "Snow forgets this account's sign-in on this PC. Your games and saves stay.",
                new DialogChoice("Cancel"), new DialogChoice("Sign out", Danger: true)) != "Sign out") return;
        _accounts.Delete(account.Id);
        await LoadAccountsAsync();
    }

    private Action? _cancelSignIn;
    private bool _signingIn;
    private Task? _signInRun;

    public bool SigningIn { get => _signingIn; private set => Set(ref _signingIn, value); }

    public Command CancelSignInCommand { get; }

    public async Task<bool> SignInAsync(string? slotId)
    {
        if (_signInRun is { } waiting)
        {
            _cancelSignIn?.Invoke();
            await waiting;
        }
        var run = new TaskCompletionSource();
        _signInRun = run.Task;
        using var cancel = new CancellationTokenSource();
        _cancelSignIn = cancel.Cancel;
        SigningIn = true;
        _reporter.Info("Sign in to EA in your browser; Snow continues once you're signed in.");
        try
        {
            var result = await Task.Run(() => _signIn.SignInAsync(slotId, makeActive: true, url => Links.Open(url.ToString()), _reporter, cancel.Token));
            _reporter.Info(result.WasKnown ? $"Signed in again as {result.Account.DisplayName}." : $"Signed in as {result.Account.DisplayName ?? "your EA account"}.");
            await LoadAccountsAsync();
            if (AccountChanged is { } changed) await changed();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or System.Net.HttpListenerException or System.Net.Sockets.SocketException)
        {
            _reporter.Warn($"Signing in didn't work: {ex.Message}");
            return false;
        }
        finally
        {
            if (_signInRun == run.Task)
            {
                _signInRun = null;
                _cancelSignIn = null;
                SigningIn = false;
            }
            run.SetResult();
        }
    }

    private void Change(Func<SnowSettings, SnowSettings> change, params string[] properties)
    {
        _store.Update(change);
        UiTask.Run(AppHost.SettingsChangedAsync());
        if (properties.Length == 0) OnPropertyChanged(string.Empty);
        foreach (var p in properties) OnPropertyChanged(p);
    }

    private static string LanguageName(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale.Replace('_', '-')).EnglishName; }
        catch (CultureNotFoundException) { return locale; }
    }
}
