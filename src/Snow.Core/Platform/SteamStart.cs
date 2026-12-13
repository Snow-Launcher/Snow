using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Snow.Core.Platform;

public enum SteamState { Ready, Starting, SignedOut, Stopped }

public static class SteamStart
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SignInTakes = TimeSpan.FromMinutes(1);

    [SupportedOSPlatform("windows")]
    public static Task<string?> EnsureAsync(Action starting, CancellationToken cancellationToken) =>
        EnsureAsync(State, Start, starting, Wait, CheckEvery, cancellationToken);

    internal static async Task<string?> EnsureAsync(Func<SteamState> state, Func<string?> start, Action starting, TimeSpan wait, TimeSpan checkEvery,
        CancellationToken cancellationToken)
    {
        switch (state())
        {
            case SteamState.Ready: return null;
            case SteamState.SignedOut: return "nobody is signed in to Steam";
            case SteamState.Stopped when start() is { } problem: return problem;
        }
        starting();
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < wait;)
        {
            await Task.Delay(checkEvery, cancellationToken).ConfigureAwait(false);
            if (state() == SteamState.Ready) return null;
        }
        return $"Steam wasn't ready after {wait.TotalSeconds:0} seconds";
    }

    internal static SteamState StateOf(TimeSpan? runningFor, bool signedIn) => runningFor switch
    {
        null => SteamState.Stopped,
        _ when signedIn => SteamState.Ready,
        { } time when time > SignInTakes => SteamState.SignedOut,
        _ => SteamState.Starting,
    };

    [SupportedOSPlatform("windows")]
    private static SteamState State()
    {
        const string active = @"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess";
        var signedIn = Registry.GetValue(active, "ActiveUser", 0) is int user && user != 0;
        var processes = Process.GetProcessesByName("steam");
        try { return StateOf(processes.Select(RunningFor).Max(), signedIn && Registry.GetValue(active, "pid", 0) is int pid && processes.Any(p => p.Id == pid)); }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private static TimeSpan? RunningFor(Process process)
    {
        try { return DateTime.Now - process.StartTime; }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return TimeSpan.Zero; }
    }

    [SupportedOSPlatform("windows")]
    private static string? Start()
    {
        if (SteamPresence.SteamDir() is not { } dir || Path.Combine(dir, "steam.exe") is var exe && !File.Exists(exe)) return "Steam wasn't found on this PC";
        try { IndependentProcess.Start(exe, "-silent"); }
        catch (System.ComponentModel.Win32Exception ex) { return $"Steam didn't start ({ex.Message})"; }
        return null;
    }
}
