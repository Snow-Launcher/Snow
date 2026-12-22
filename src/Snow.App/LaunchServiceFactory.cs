namespace Snow.App;

public sealed class LaunchServiceFactory(SnowSession session, GameResolver resolver, LaunchTools tools, ISettingsStore settings, ServerBrowser servers)
{
    public LaunchService Create(LsxHost? sharedLsx = null) => new(session, resolver, new CloudSaves(session, tools.Wine, settings), tools, sharedLsx, servers);
}
