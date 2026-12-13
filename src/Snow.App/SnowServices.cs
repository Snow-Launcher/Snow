using Microsoft.Extensions.DependencyInjection;
using Snow.Content.Download;
using Snow.Content.Install;
using Snow.Core.Game;
using Snow.Core.Auth;
using Snow.Core.Platform;

namespace Snow.App;

public static class SnowServices
{
    public static IServiceCollection AddSnow(this IServiceCollection services)
    {
        services.AddSingleton(_ => AccountStore.CreateDefault());
        services.AddSingleton<OAuthOptions>();
        services.AddSingleton<SnowSession>();
        services.AddSingleton<AccountSignIn>();
        services.AddSingleton<DownloadThrottle>();
        services.AddSingleton<ISettingsStore, SettingsStore>();
        services.AddSingleton<Notifications>();
        services.AddSingleton<LaunchProfiles>();
        services.AddSingleton<LsxAccountFactory>();
        services.AddSingleton<HostServices>();
        services.AddSingleton<IWineEnvironment, WineEnvironment>();
        services.AddSingleton(sp => MachineRegistry.Create(sp.GetRequiredService<IWineEnvironment>()));
        services.AddSingleton<InstallLocator>();
        services.AddSingleton<PrefixSetup>();
        services.AddSingleton<LaunchLanguage>();
        services.AddSingleton<LaunchTools>();
        services.AddSingleton<Dxvk>();
        services.AddSingleton<PunkBuster>();
        services.AddSingleton<PunkBusterSetup>();
        services.AddSingleton<GameUninstall>();
        services.AddSingleton<GameMove>();

        services.AddSingleton<GameResolver>();
        services.AddSingleton<LibraryService>();
        services.AddSingleton<ActivationService>();
        services.AddSingleton<OfferDownloader>();
        services.AddSingleton<GameSetup>();
        services.AddSingleton<GameFolderAccess>();
        services.AddSingleton<GameUpdates>();
        services.AddSingleton<GameLanguageFiles>();
        services.AddSingleton<InstallService>();
        services.AddSingleton<FriendsHub>();
        services.AddSingleton<EaPlayMembership>();
        services.AddSingleton<EaPlayVault>();
        services.AddSingleton<FriendLocator>();
        services.AddSingleton<BattleReportService>();
        services.AddSingleton<ServerBrowser>();
        services.AddSingleton<SiteApi>();

        services.AddSingleton<LaunchServiceFactory>();
        services.AddTransient(sp => sp.GetRequiredService<LaunchServiceFactory>().Create());
        services.AddSingleton<SnowHostFactory>();
        return services;
    }
}
