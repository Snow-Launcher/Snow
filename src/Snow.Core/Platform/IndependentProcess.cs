using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Snow.Core.Platform;

public static class IndependentProcess
{
    private const uint CreateProcessAccess = 0x0080;
    private const uint ExtendedStartupInfo = 0x00080000;
    private const uint UnicodeEnvironment = 0x00000400;
    private static readonly IntPtr ParentProcessAttribute = 0x00020000;

    public static void Start(string program, string arguments)
    {
        if (OperatingSystem.IsWindows() && StartUnderDesktop(program, arguments)) return;
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false };
        foreach (var name in start.Environment.Keys.Where(IsSteams).ToList()) start.Environment.Remove(name);
        Process.Start(start)?.Dispose();
    }

    internal static bool IsSteams(string variable) =>
        variable.StartsWith("Steam", StringComparison.OrdinalIgnoreCase) || variable.StartsWith("ENABLE_VK_LAYER_VALVE", StringComparison.OrdinalIgnoreCase);

    internal static string EnvironmentBlock(IDictionary variables)
    {
        var block = new StringBuilder();
        foreach (var name in variables.Keys.Cast<string>().Where(n => !IsSteams(n)).Order(StringComparer.OrdinalIgnoreCase))
            block.Append(name).Append('=').Append(variables[name]).Append('\0');
        return block.Append('\0').ToString();
    }

    [SupportedOSPlatform("windows")]
    private static bool StartUnderDesktop(string program, string arguments)
    {
        if (GetWindowThreadProcessId(GetShellWindow(), out var desktop) == 0) return false;
        var parent = OpenProcess(CreateProcessAccess, false, desktop);
        if (parent == IntPtr.Zero) return false;
        IntPtr attributes = IntPtr.Zero, parentValue = IntPtr.Zero, environment = IntPtr.Zero;
        var initialized = false;
        try
        {
            IntPtr size = 0;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            initialized = InitializeProcThreadAttributeList(attributes, 1, 0, ref size);
            parentValue = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(parentValue, parent);
            if (!initialized || !UpdateProcThreadAttribute(attributes, 0, ParentProcessAttribute, parentValue, IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) return false;
            environment = Marshal.StringToHGlobalUni(EnvironmentBlock(Environment.GetEnvironmentVariables()));
            var startup = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Attributes = attributes };
            if (!CreateProcess(program, $"\"{program}\" {arguments}\0".ToCharArray(), IntPtr.Zero, IntPtr.Zero, false, ExtendedStartupInfo | UnicodeEnvironment,
                    environment, Path.GetDirectoryName(program), ref startup, out var started)) return false;
            CloseHandle(started.Thread);
            CloseHandle(started.Process);
            return true;
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(parentValue);
            Marshal.FreeHGlobal(environment);
            CloseHandle(parent);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharsWide, CharsHigh, Fill, Flags;
        public short Show, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string program, char[] commandLine, IntPtr processSecurity, IntPtr threadSecurity,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, IntPtr environment, string? directory, ref StartupInfoEx startup, out ProcessInformation started);
}
