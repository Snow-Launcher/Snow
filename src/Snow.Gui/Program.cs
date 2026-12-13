using Snow.Gui.ViewModels;
using Avalonia;
using Snow.Gui.Services;

namespace Snow.Gui;

internal static class Program
{
    public static bool StartInTray { get; private set; }

    public static string? StartLink { get; private set; }

    public static SingleInstance? Instance { get; private set; }

    public static Snow.App.ProgramFile File { get; private set; } = new(null);

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Snow.App.ErrorLog.Write("crash", e.ExceptionObject as Exception);
        if (args.Length > 0 && args[0] == Snow.App.SystemFixes.ApplyEaStubArgument) return Snow.App.SystemFixes.ApplyEaStubHere();
        if (args.Length > 0 && args[0] == Snow.App.SystemFixes.GravatarOnArgument) return Snow.App.SystemFixes.SetGravatarHere(on: true);
        if (args.Length > 0 && args[0] == Snow.App.SystemFixes.GravatarOffArgument) return Snow.App.SystemFixes.SetGravatarHere(on: false);
        if (args.Length > 0 && args[0] == Snow.Core.Platform.SteamGameHost.Argument) return Snow.Core.Platform.SteamGameHost.Run();
        if (args.Length > 0 && args[0] == Snow.App.GameFolderAccess.GrantArgument) return Snow.App.GameFolderAccess.GrantHere(args[1..]);
        if (args.Length > 0 && Snow.Core.Auth.QrcScheme.IsCallback(args[0]))
        {
            var forwardProblem = Snow.Core.Auth.QrcScheme.ForwardToLoopbackAsync(args[0], new Snow.Core.Auth.OAuthOptions().LocalCallback, CancellationToken.None)
                .GetAwaiter().GetResult();
            if (forwardProblem is null) return 0;
            Console.Error.WriteLine(forwardProblem);
            return 1;
        }
        File = Snow.App.ProgramFile.Running();
        WaitForPrevious(args);
        StartLink = args.FirstOrDefault(a => Snow.Core.Battlelog.SnowScheme.IsLink(a) || Snow.Core.Platform.DiscordLaunchScheme.IsLink(a));
        StartInTray = StartLink is not null ? IsLaunchLink(StartLink) : args.Contains("--tray");
        Instance = SingleInstance.Claim(showWindow: !StartInTray, StartLink);
        if (Instance is null) return 0;
        if (OperatingSystem.IsWindows())
        {
            Snow.App.WindowsAppId.UseForProcess();
            UiTask.Run(Task.Run(Snow.App.MenuEntry.EnsureAppId));
        }
        using var quitOnTerm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM,
            signal => signal.Cancel = App.QuitFromSignal());
        using (Instance)
        {
            var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
            App.StopAfterSystemShutdown();
            return exitCode;
        }
    }

    public static bool IsLaunchLink(string link)
    {
        try { return Snow.Core.Battlelog.SnowLink.Parse(link).Action == Snow.Core.Battlelog.SnowAction.Launch; }
        catch (InvalidOperationException) { return false; }
    }

    public const string AfterArgument = "--after";

    private static void WaitForPrevious(string[] args)
    {
        var at = Array.IndexOf(args, AfterArgument);
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) return;
        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(pid);
            previous.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
