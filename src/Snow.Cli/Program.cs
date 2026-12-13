using Microsoft.Extensions.DependencyInjection;
using Snow.Cli;

if (args.Length > 0 && args[0] == Snow.Core.Platform.SteamGameHost.Argument) return Snow.Core.Platform.SteamGameHost.Run();
if (args.Length > 0 && args[0] == GameFolderAccess.GrantArgument) return GameFolderAccess.GrantHere(args[1..]);

PlainConsole.UseWhereSymbolsDontPrint();
await using var services = new ServiceCollection().AddSnow().AddSnowCli()
    .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
var options = services.GetRequiredService<OAuthOptions>();
services.GetRequiredService<DownloadThrottle>().BytesPerSecond = services.GetRequiredService<ISettingsStore>().Load().DownloadLimit;

if (args.Length > 0 && QrcScheme.IsCallback(args[0]))
{
    if (await QrcScheme.ForwardToLoopbackAsync(args[0], options.LocalCallback, CancellationToken.None) is not { } forwardProblem) return 0;
    Console.Error.WriteLine(forwardProblem);
    return 1;
}

if (args.Length > 0 && Link2EaScheme.IsLink(args[0]))
{
    ConsoleWindow.HideIfOwn();
    return await services.GetRequiredService<LaunchCommands>().HandleLink2EaAsync(args[0]);
}

if (args.Length > 0 && SnowScheme.IsLink(args[0]))
{
    return await services.GetRequiredService<LaunchCommands>().HandleSnowLinkAsync(args[0]);
}

if (args.FirstOrDefault() != "uninstall") SnowSetupCommands.TryAutoRegisterScheme();

if (args.Length == 0 && SnowSetupCommands.IsDownloadedCopy()) return await services.GetRequiredService<SnowSetupCommands>().FirstRunAsync();

if (args.Length == 0 || HelpText.IsHelpFlag(args[0]))
{
    Console.WriteLine(HelpText.Overview);
    return 0;
}

if (CommandTable.Find(args) is not { } match)
{
    if (HelpText.For(args[0]) is { } groupHelp)
    {
        Console.Error.WriteLine(groupHelp);
        return 2;
    }
    Console.Error.WriteLine($"Unknown command: {args[0]}. See: snow --help");
    return 2;
}

if (match.AsksForHelp(args))
{
    Console.WriteLine(HelpText.For(match.Command.Group));
    return 0;
}

try
{
    return await match.Command.RunAsync(new CliContext(services, match.ArgsFor(args)));
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}
