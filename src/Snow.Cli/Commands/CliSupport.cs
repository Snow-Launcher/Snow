namespace Snow.Cli;

internal static class CliSupport
{
    internal static bool HasBattlelogJoin(string alias) => GameResolver.HasBattlelogJoin(alias);

    internal static (string Game, string? Dir) ParseGameAndDir(string[] args)
    {
        var profileName = ValueAfter(args, "--profile") ?? ValueAfter(args, "-p");
        var rest = args.Skip(1).Where(a => !a.StartsWith('-') && a != profileName).ToList();
        static bool IsPath(string s) => s.Contains('\\') || s.Contains('/') || Directory.Exists(s);
        if (rest.Count == 0) return (KnownGames.Bf3.Alias, null);
        if (rest.Count == 1) return IsPath(rest[0]) ? (KnownGames.Bf3.Alias, rest[0]) : (rest[0], null);
        return (rest[0], rest[1]);
    }

    internal static bool IsVu(string[] args) => args.Length > 1 && args[1].Equals("vu", StringComparison.OrdinalIgnoreCase);

    internal static async Task<int?> QueueInHostAsync(HostCommand command, ConsoleDownloadProgress progress)
    {
        using var cts = new CancellationTokenSource();
        using var stopSignals = StopOnSignals(cts);
        try
        {
            var code = await HostControl.TryRunAsync(command, ConsoleReporter.Instance, progress, cts.Token);
            if (code == 3) Console.WriteLine("Paused. Go on with: snow downloads resume " + command.Game);
            return code;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine();
            Console.WriteLine("Stopped watching; it carries on in Snow. See: snow downloads");
            return 0;
        }
    }

    internal static int RunElevated(string arguments)
    {
        var self = Environment.ProcessPath!;
        var psi = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo(self, arguments) { UseShellExecute = true, Verb = "runas" }
            : new System.Diagnostics.ProcessStartInfo("sudo", $"\"{self}\" {arguments}") { UseShellExecute = false };
        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return 1;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return 1; }
    }

    internal static string? ValueAfter(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    internal static string Human(long bytes) => DiskSpace.Human(bytes);

    internal static IDisposable StopOnSignals(CancellationTokenSource cts)
    {
        var registrations = new[] { System.Runtime.InteropServices.PosixSignal.SIGINT,
                System.Runtime.InteropServices.PosixSignal.SIGTERM, System.Runtime.InteropServices.PosixSignal.SIGHUP }
            .Select(signal => System.Runtime.InteropServices.PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                cts.Cancel();
            }))
            .ToArray();
        return new SignalRegistrations(registrations);
    }

    internal static bool OpenBrowserOrPrint(Uri url)
    {
        try
        {
            using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.ToString())
            {
                UseShellExecute = true,
            });
            Console.WriteLine("If it does not open, paste this address yourself:");
            Console.WriteLine(url);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            Console.WriteLine($"No browser could be started ({ex.Message}). Open this address yourself:");
            Console.WriteLine(url);
            return false;
        }
    }
}
