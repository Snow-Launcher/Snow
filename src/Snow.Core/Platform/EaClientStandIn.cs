using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Snow.Core.Platform;

public static class EaClientStandIn
{
    private static readonly TimeSpan StartGrace = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(3);

    private static readonly Lock Gate = new();
    private static Process? _running;
    private static int _games;

    public static string Program => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sdiagnhost.exe");

    internal static bool StandsIn(string? clientPath) => string.Equals(clientPath, Program, StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static string? ClientPath()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Origin");
        return key?.GetValue("ClientPath") as string;
    }

    [SupportedOSPlatform("windows")]
    public static string? KeepRunningFor(Func<bool> gameRuns) =>
        StandsIn(ClientPath()) ? KeepRunning(gameRuns, StartGrace, Poll, out _) : null;

    internal static string? KeepRunning(Func<bool> gameRuns, TimeSpan startGrace, TimeSpan poll, out Task stopped)
    {
        stopped = Task.CompletedTask;
        lock (Gate)
        {
            if (_running is null or { HasExited: true })
            {
                _running?.Dispose();
                _running = null;
                try { _running = Process.Start(new ProcessStartInfo(Program) { UseShellExecute = false, CreateNoWindow = true }); }
                catch (Win32Exception ex) { return ex.Message; }
                if (_running is null) return "it didn't start";
            }
            _games++;
        }
        stopped = Task.Run(async () =>
        {
            try { await WaitForEndAsync(gameRuns, startGrace, poll).ConfigureAwait(false); }
            finally { Release(); }
        });
        return null;
    }

    private static async Task WaitForEndAsync(Func<bool> gameRuns, TimeSpan startGrace, TimeSpan poll)
    {
        var until = DateTime.UtcNow + startGrace;
        while (DateTime.UtcNow < until && !gameRuns()) await Task.Delay(poll).ConfigureAwait(false);
        while (gameRuns()) await Task.Delay(poll).ConfigureAwait(false);
    }

    private static void Release()
    {
        lock (Gate)
        {
            if (--_games > 0 || _running is null) return;
            try { _running.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            _running.Dispose();
            _running = null;
        }
    }

    internal static int? RunningId
    {
        get { lock (Gate) return _running is { HasExited: false } process ? process.Id : null; }
    }
}
