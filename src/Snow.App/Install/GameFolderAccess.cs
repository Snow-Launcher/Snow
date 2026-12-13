using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Snow.App;

public sealed class GameFolderAccess
{
    public const string GrantArgument = "--allow-game-folder";

    private const uint AddFile = 0x2;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const int AccessDenied = 5;

    public Func<string, Task<bool>>? Ask { get; set; }

    public async Task<bool> EnsureAsync(string name, string dir, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows() || Locked(dir) is not { } locked) return true;
        reporter.Info($"{name}: {locked} can only be changed by administrators, as the EA app set it up. Windows asks for permission once, so Snow can change the game's files.");
        if (Ask is not null && !await Ask(name).WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            reporter.Warn($"{name}: cancelled, nothing was changed. Snow needs your permission to change the game's files.");
            return false;
        }
        await RunElevatedAsync(dir, cancellationToken).ConfigureAwait(false);
        if (Locked(dir) is not { } still) return true;
        reporter.Warn($"{name}: Snow may not change {still}, so nothing was changed. Try again and choose Yes when Windows asks for permission.");
        return false;
    }

    public static bool NeedsPermission(string? dir) => OperatingSystem.IsWindows() && dir is not null && Locked(dir) is not null;

    public static int GrantHere(IReadOnlyList<string> arguments)
    {
        if (!OperatingSystem.IsWindows() || arguments is not [var dir, var user] || !LooksLikeGame(dir) || !IsAccount(user)) return 1;
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"), GrantArguments(dir, user)) { CreateNoWindow = true, UseShellExecute = false });
        if (process is null) return 1;
        process.WaitForExit();
        return process.ExitCode;
    }

    internal static bool LooksLikeGame(string dir) =>
        Path.IsPathFullyQualified(dir) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))) is not null &&
        Directory.Exists(Path.Combine(dir, "__Installer"));

    internal static string GrantArguments(string dir, string user) =>
        $"\"{Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))}\" /grant *{user}:(OI)(CI)M *{user}:M /T /C /Q";

    [SupportedOSPlatform("windows")]
    internal static string CurrentUser()
    {
        using var user = WindowsIdentity.GetCurrent();
        return user.User!.Value;
    }

    [SupportedOSPlatform("windows")]
    internal static string? Locked(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var everywhere = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateDirectories(dir, "*", everywhere).Prepend(dir).FirstOrDefault(Refuses);
    }

    [SupportedOSPlatform("windows")]
    private static bool IsAccount(string user)
    {
        try { return new SecurityIdentifier(user).IsAccountSid(); }
        catch (ArgumentException) { return false; }
    }

    [SupportedOSPlatform("windows")]
    private static async Task RunElevatedAsync(string dir, CancellationToken cancellationToken)
    {
        if (Environment.ProcessPath is not { } self) return;
        var start = new ProcessStartInfo(self) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var argument in new[] { GrantArgument, Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), CurrentUser() }) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is not null) await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static bool Refuses(string folder)
    {
        using var handle = CreateFile(Path.GetFullPath(folder), AddFile, ShareAll, 0, OpenExisting, BackupSemantics, 0);
        return handle.IsInvalid && Marshal.GetLastPInvokeError() == AccessDenied;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}
