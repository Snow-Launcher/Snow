using System.Diagnostics;
using System.Net.Sockets;

namespace Snow.App;

public static class SystemFixes
{
    public const string PingFile = "/etc/sysctl.d/60-snow-ping.conf";
    private const string PingLine = "net.ipv4.ping_group_range = 0 2147483647";

    public static bool PingWorks
    {
        get
        {
            if (!OperatingSystem.IsLinux()) return true;
            try { using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Icmp); return true; }
            catch (SocketException) { return false; }
        }
    }

    public static bool PingIsOurs => OperatingSystem.IsLinux() && File.Exists(PingFile);

    public static bool CanAsk => OperatingSystem.IsLinux() && File.Exists("/usr/bin/pkexec") && !InFlatpak;

    public static bool InFlatpak => File.Exists("/.flatpak-info");

    public static string PingCommands =>
        $"echo '{PingLine}' | sudo tee {PingFile}\nsudo sysctl --system";

    public static Task<bool> SetPingAsync(bool on) => RunAsRootAsync(on
        ? $"printf '%s\\n' '# Snow: lets games under Wine show their ping (snow removes this when you turn it off)' '{PingLine}' > {PingFile} && sysctl -q -p {PingFile}"
        : $"rm -f {PingFile} && sysctl -q -w net.ipv4.ping_group_range='1 0'");

    public static bool CanAskForGravatar => (OperatingSystem.IsWindows() && !Snow.Core.Platform.Wine.IsNeeded) || CanAsk;

    public const string GravatarOnArgument = "--gravatar-system-on";
    public const string GravatarOffArgument = "--gravatar-system-off";

    public static int SetGravatarHere(bool on)
    {
        try
        {
            _ = on ? GravatarSetup.Apply() : GravatarSetup.Remove();
            return GravatarSetup.HostsReady == on ? 0 : 1;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return 1; }
    }

    public static async Task<bool> SetGravatarAsync(bool on)
    {
        if (OperatingSystem.IsWindows() && !Snow.Core.Platform.Wine.IsNeeded)
        {
            await RunElevatedHereAsync(on ? GravatarOnArgument : GravatarOffArgument).ConfigureAwait(false);
            return GravatarSetup.HostsReady == on;
        }
        const string marker = "# snow: gravatar relay for BF4";
        const string sysctl = "/etc/sysctl.d/60-snow-gravatar.conf";
        return await RunAsRootAsync(on
            ? $"(grep -qF '{marker}' /etc/hosts || printf '%s\\n' '127.0.0.1 www.gravatar.com {marker}' >> /etc/hosts) && " +
              $"printf '%s\\n' '# Snow Gravatar relay for BF4 listens on port 80 (snow gravatar off removes this)' 'net.ipv4.ip_unprivileged_port_start=80' > {sysctl} && " +
              "sysctl -q -w net.ipv4.ip_unprivileged_port_start=80"
            : $"sed -i '/{marker}/d' /etc/hosts && rm -f {sysctl} && sysctl -q -w net.ipv4.ip_unprivileged_port_start=1024");
    }

    public static bool EaStubMissing =>
        OperatingSystem.IsWindows() && !Snow.Core.Platform.Wine.IsNeeded && (!Snow.LocalServer.EaClientRedirect.IsApplied || Link2EaMissing);

    private static bool Link2EaMissing => File.Exists(SelfUpdate.InstalledPath) && !Snow.Core.Battlelog.Link2EaScheme.IsTakenBy(SelfUpdate.InstalledPath);

    public const string ApplyEaStubArgument = "--apply-ea-stub";

    public static int ApplyEaStubHere() => new Snow.LocalServer.EaClientRedirect().Apply(out _) ? 0 : 1;

    public static async Task<string?> ApplyEaStubAsync()
    {
        if (Link2EaMissing) Snow.Core.Battlelog.Link2EaScheme.Take(SelfUpdate.InstalledPath);
        if (Snow.LocalServer.EaClientRedirect.IsApplied) return null;
        if (Environment.ProcessPath is not { } self) return "Snow couldn't find its own program file.";
        int exitCode;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(self, ApplyEaStubArgument) { UseShellExecute = true, Verb = "runas" });
            if (process is null) return "Windows didn't start the elevated step.";
            await process.WaitForExitAsync().ConfigureAwait(false);
            exitCode = process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return "admin rights were not granted."; }
        return EaStubMissing ? $"the elevated step didn't change the registry (exit code {exitCode})." : null;
    }

    private static async Task<int?> RunElevatedHereAsync(string argument)
    {
        if (Environment.ProcessPath is not { } self) return null;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(self, argument) { UseShellExecute = true, Verb = "runas" });
            if (process is null) return null;
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private static async Task<bool> RunAsRootAsync(string script)
    {
        if (!CanAsk) return false;
        try
        {
            var start = new ProcessStartInfo("/usr/bin/pkexec") { UseShellExecute = false };
            foreach (var arg in new[] { "/bin/sh", "-c", script }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            if (process is null) return false;
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
}
