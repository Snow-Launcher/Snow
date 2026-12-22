using Snow.Core.Battlelog;
using Snow.Core.Game;

namespace Snow.App;

public sealed record LaunchOptions(string? InstallDir = null, string? SteamAppId = null, bool StubEa = false, bool Verbose = false, string? Profile = null,
    bool FromSteam = false, Func<int, Task>? Paused = null, string? GameArgs = null);

public sealed record VuLaunchOptions(string? Bf3Dir = null, string ExtraArgs = "", bool UseLsx = false, bool StubEa = false, bool Verbose = false,
    string? Profile = null);

public sealed record PreparedLaunch(GameProfile Profile, GameInstall Install, GameLaunchRequest Request);

public sealed class LaunchService
{
    private readonly LaunchContext _context;
    private readonly DirectLauncher _direct;
    private readonly BattlelogJoiner _battlelog;
    private readonly VuLauncher _vu;

    public LaunchService(SnowSession session, GameResolver resolver, CloudSaves cloud, LaunchTools tools, LsxHost? sharedLsx = null, ServerBrowser? servers = null)
    {
        _context = new LaunchContext(session, resolver, cloud, tools, sharedLsx);
        _direct = new DirectLauncher(_context);
        _battlelog = new BattlelogJoiner(_context, servers);
        _vu = new VuLauncher(_context);
    }

    public CloudSaves Cloud => _context.Cloud;

    public string? LastActivity => _context.LastActivity;

    public static string? ActivityOf(string? commandLine) =>
        System.Text.RegularExpressions.Regex.Match(commandLine ?? "", @"-webMode\s+(\w+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups[1].Value.ToUpperInvariant() switch { "SP" => "Campaign", "COOP" => "Co-op", _ => null }
            : null;

    public event Action<GameProfile>? Starting { add => _context.Starting += value; remove => _context.Starting -= value; }

    public event Action<GameProfile, string>? GameStarted { add => _context.GameStarted += value; remove => _context.GameStarted -= value; }

    public event Action<GameProfile, Snow.Content.Social.Presence.SnowPlay>? ServerJoined { add => _context.ServerJoined += value; remove => _context.ServerJoined -= value; }

    public event Action<GameProfile>? VuStarted { add => _vu.VuStarted += value; remove => _vu.VuStarted -= value; }

    public event Action<string, string?>? VuServerJoined { add => _vu.VuServerJoined += value; remove => _vu.VuServerJoined -= value; }

    public event Action<string>? VuConsoleLine { add => _vu.VuConsoleLine += value; remove => _vu.VuConsoleLine -= value; }

    public event Action? VuServerLeft { add => _vu.VuServerLeft += value; remove => _vu.VuServerLeft -= value; }

    public Task<PreparedLaunch?> PrepareAsync(GameProfile profile, LaunchOptions options, IReporter reporter, CancellationToken cancellationToken = default) =>
        _direct.PrepareAsync(profile, options, reporter, cancellationToken);

    public Task<bool> LaunchAsync(GameProfile profile, LaunchOptions options, IReporter reporter, CancellationToken cancellationToken = default) =>
        _direct.LaunchAsync(profile, options, reporter, cancellationToken);

    public static async Task WaitWhileRunningAsync(string installDir, TimeSpan grace, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(grace, cancellationToken).ConfigureAwait(false);
            while (GameLauncher.IsAnyRunningUnder(installDir)) await Task.Delay(2000, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    public Task<bool> JoinAsync(GameProfile profile, string guid, string? password, string role, bool viaEaApp, bool verbose,
        IReporter reporter, string? friendPersonaId = null, CancellationToken cancellationToken = default) =>
        ServerBrowser.IsGatewayGame(profile.Id)
            ? JoinByGameIdAsync(profile, guid, password, role, verbose, reporter, cancellationToken)
            : _battlelog.JoinAsync(profile, guid, password, role, viaEaApp, verbose, reporter, friendPersonaId, cancellationToken);

    private async Task<bool> JoinByGameIdAsync(GameProfile profile, string gameId, string? password, string role, bool verbose, IReporter reporter,
        CancellationToken cancellationToken)
    {
        if (profile.Id == "bfv")
        {
            reporter.Warn("Battlefield V ignores a server it's started for, so join from inside Battlefield V.");
            return false;
        }
        if (!string.IsNullOrEmpty(password) && !LauncherJoinArgs.IsPassablePassword(password))
        {
            reporter.Warn($"Snow can't hand this password to {profile.DisplayName}: it starts the game with it, and spaces, quotes and dashes don't survive that. Join from the game's own server browser.");
            return false;
        }
        if (!LauncherJoinArgs.IsGameId(gameId))
        {
            reporter.Warn($"Snow can't join this {profile.DisplayName} server: EA's server list gave no game id for it.");
            return false;
        }
        if (_context.Locator.Locate(profile, null) is { } install && GameLauncher.IsAnyRunningUnder(install.InstallDir))
        {
            reporter.Warn($"{profile.DisplayName} is already running. Close it first, or join from its own server browser.");
            return false;
        }
        return await _direct.LaunchAsync(profile, new LaunchOptions(Verbose: verbose, GameArgs: LauncherJoinArgs.For(gameId, role == "spectator", password)), reporter, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> PlaySoloAsync(GameProfile profile, string? coopMission, string difficulty, string? launchProfile, IReporter reporter,
        CancellationToken cancellationToken = default) =>
        _battlelog.PlaySoloAsync(profile, coopMission, difficulty, launchProfile, reporter, cancellationToken);

    public static bool StartsThroughBattlelog(string gameId) => gameId is "bf3" or "bfh";

    public static bool HasCampaign(string gameId) => gameId is "bf3" or "bf4" or "bfh";

    public Task<bool> JoinVuAsync(string serverId, string? password, bool spectate, IReporter reporter, CancellationToken cancellationToken = default) =>
        _vu.JoinAsync(serverId, password, spectate, reporter, cancellationToken);

    public Task<bool> InstallVuAsync(IReporter reporter, CancellationToken cancellationToken = default) =>
        _vu.InstallAsync(reporter, cancellationToken);

    public Task<bool> LaunchVuAsync(VuLaunchOptions options, IReporter reporter, CancellationToken cancellationToken = default) =>
        _vu.LaunchAsync(options, reporter, cancellationToken);
}

internal static class LaunchRequestProfile
{
    public static GameLaunchRequest WithProfile(this GameLaunchRequest request, LaunchProfile? profile) =>
        profile is null ? request : request with { ExtraArgs = profile.Args, ExtraEnvironment = profile.Variables };
}
