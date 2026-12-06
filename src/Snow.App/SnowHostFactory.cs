namespace Snow.App;

public sealed record HostServices(SnowSession Session, GameResolver Resolver, LibraryService Library, InstallService Installs, GameUpdates Updates,
    FriendsHub Friends, LaunchServiceFactory Launches, SiteApi Site, Snow.Content.Download.DownloadThrottle Throttle, LaunchTools Tools,
    ISettingsStore Settings, Notifications Notifications, GameLanguageFiles LanguageFiles);

public sealed class SnowHostFactory(HostServices services)
{
    public SnowHost Create(HostOptions options, IReporter reporter) => new(services, options, reporter);
}
