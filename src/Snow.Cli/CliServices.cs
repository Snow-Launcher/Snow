using Microsoft.Extensions.DependencyInjection;

namespace Snow.Cli;

internal static class CliServices
{
    public static IServiceCollection AddSnowCli(this IServiceCollection services)
    {
        services.AddTransient<CloudSaves>();
        services.AddTransient<GameArgument>();
        services.AddTransient<AccountCommands>();
        services.AddTransient<ActivationCommands>();
        services.AddTransient<EaPlayCommands>();
        services.AddTransient<FriendsCommands>();
        services.AddTransient<GameFileCommands>();
        services.AddTransient<HostCommands>();
        services.AddTransient<LaunchCommands>();
        services.AddTransient<LibraryCommands>();
        services.AddTransient<ReportCommands>();
        services.AddTransient<ServerCommands>();
        services.AddTransient<SettingsCommands>();
        services.AddTransient<SnowSetupCommands>();
        services.AddTransient<WineCommands>();
        return services;
    }
}
