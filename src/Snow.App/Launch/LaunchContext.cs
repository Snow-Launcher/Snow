using Snow.Content.Social.Presence;
using Snow.Core.Auth;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

internal sealed class LaunchContext(SnowSession session, GameResolver resolver, CloudSaves cloud, LaunchTools tools, LsxHost? sharedLsx)
{
    public IWineEnvironment Wine => tools.Wine;

    public InstallLocator Locator => tools.Locator;

    public PrefixSetup Prefix => tools.Prefix;

    public LaunchTools Tools => tools;

    public LaunchLanguage Language => tools.Language;

    public SnowSession Session => session;

    public ActivationService Activation => new(session);

    public GameResolver Resolver => resolver;

    public CloudSaves Cloud => cloud;

    public SnowSettings Settings => tools.Settings.Load();

    public LsxHost? SharedLsx => sharedLsx;

    public string? LastActivity { get; private set; }

    public event Action<GameProfile>? Starting;
    public event Action<GameProfile, string>? GameStarted;
    public event Action<GameProfile, SnowPlay>? ServerJoined;

    public LsxHost OwnLsx(StoredAccount account, IReadOnlyCollection<GameProfile> games, IReporter reporter, bool verbose) =>
        new(tools.LsxAccounts.Create(session, account, games, reporter), reporter, verbose);

    public void RaiseStarting(GameProfile profile) => Starting?.Invoke(profile);

    public void RaiseStarted(GameProfile profile, string installDir, string? activity)
    {
        LastActivity = activity;
        GameStarted?.Invoke(profile, installDir);
    }

    public void RaiseServerJoined(GameProfile profile, SnowPlay play) => ServerJoined?.Invoke(profile, play);

    public bool TryProfile(string gameId, string? name, IReporter reporter, out LaunchProfile? profile)
    {
        profile = tools.Profiles.Pick(gameId, name, out var missing);
        if (missing is not null)
        {
            var known = tools.Profiles.For(gameId);
            reporter.Warn($"No launch profile '{missing}' for {gameId}{(known.Count > 0 ? $" (it has: {string.Join(", ", known.Select(p => p.Name))})" : "")}.");
            return false;
        }
        if (profile is not null) reporter.Info($"Profile: {profile.Name}.");
        return true;
    }

    public LaunchProfile? ProfileOrNull(string gameId, string? name, IReporter reporter) =>
        TryProfile(gameId, name, reporter, out var profile) ? profile : null;
}
