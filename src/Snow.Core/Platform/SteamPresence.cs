using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Snow.Core.Platform;

public sealed class SteamPresence : IDisposable
{
    private const uint LoadWithAlteredSearchPath = 0x8;

    private static readonly string[] AppVariables = ["SteamAppId", "SteamGameId", "SteamOverlayGameId"];

    private static readonly string[] ClientVersions = ["SteamClient021", "SteamClient020", "SteamClient017"];

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CreateInterfaceFn([MarshalAs(UnmanagedType.LPStr)] string name, IntPtr returnCode);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int CreateSteamPipeFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool ReleaseSteamPipeFn(IntPtr self, int pipe);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int ConnectToGlobalUserFn(IntPtr self, int pipe);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void ReleaseUserFn(IntPtr self, int pipe, int user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    private readonly IntPtr _client;
    private readonly int _pipe;
    private readonly int _user;

    private SteamPresence(IntPtr client, int pipe, int user)
    {
        _client = client;
        _pipe = pipe;
        _user = user;
    }

    [SupportedOSPlatform("windows")]
    public static SteamPresence? Register(string steamAppId, out string? problem)
    {
        problem = null;
        if (!Environment.Is64BitProcess) { problem = "Snow isn't running as a 64-bit process"; return null; }
        if (SteamDir() is not { } dir) { problem = "Steam's folder wasn't found"; return null; }
        var dll = Path.Combine(dir, "steamclient64.dll");
        if (!File.Exists(dll)) { problem = $"{dll} doesn't exist"; return null; }

        foreach (var name in AppVariables) Environment.SetEnvironmentVariable(name, steamAppId);
        var module = LoadLibraryExW(dll, IntPtr.Zero, LoadWithAlteredSearchPath);
        if (module == IntPtr.Zero) { problem = $"Steam's client library didn't load (error {Marshal.GetLastWin32Error()})"; return null; }
        if (!NativeLibrary.TryGetExport(module, "CreateInterface", out var export)) { problem = "Steam's client library has no CreateInterface"; return null; }
        var create = Marshal.GetDelegateForFunctionPointer<CreateInterfaceFn>(export);

        foreach (var version in ClientVersions)
        {
            var client = create(version, IntPtr.Zero);
            if (client == IntPtr.Zero) continue;
            var pipe = Slot<CreateSteamPipeFn>(client, 0)(client);
            if (pipe == 0) { problem = "Steam isn't running"; return null; }
            var user = Slot<ConnectToGlobalUserFn>(client, 2)(client, pipe);
            if (user == 0)
            {
                Slot<ReleaseSteamPipeFn>(client, 1)(client, pipe);
                problem = "Steam didn't accept the connection (not signed in?)";
                return null;
            }
            return new SteamPresence(client, pipe, user);
        }
        problem = "Steam's client library doesn't offer a known interface version";
        return null;
    }

    public static void ForgetApp()
    {
        foreach (var name in AppVariables) Environment.SetEnvironmentVariable(name, null);
    }

    [SupportedOSPlatform("windows")]
    public static string? LoadOverlay()
    {
        if (SteamDir() is not { } dir) return "Steam's folder wasn't found";
        var dll = Path.Combine(dir, "GameOverlayRenderer64.dll");
        if (!File.Exists(dll)) return $"{dll} doesn't exist";
        return LoadLibraryExW(dll, IntPtr.Zero, LoadWithAlteredSearchPath) == IntPtr.Zero ? $"it didn't load (error {Marshal.GetLastWin32Error()})" : null;
    }

    public void Dispose()
    {
        Slot<ReleaseUserFn>(_client, 4)(_client, _pipe, _user);
        Slot<ReleaseSteamPipeFn>(_client, 1)(_client, _pipe);
    }

    private static T Slot<T>(IntPtr instance, int index) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, index * IntPtr.Size));
    }

    [SupportedOSPlatform("windows")]
    private static string? SteamDir()
    {
        var path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                   ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        return path is { Length: > 0 } && Directory.Exists(path) ? Path.GetFullPath(path) : null;
    }
}
