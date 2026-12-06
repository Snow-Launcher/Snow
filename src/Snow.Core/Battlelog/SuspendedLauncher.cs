using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Snow.Core.Battlelog;

[SupportedOSPlatform("windows")]
public static class SuspendedLauncher
{
    private const uint CREATE_SUSPENDED = 0x00000004;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint ResumeFailed = 0xFFFFFFFF;

    public static (int Pid, Action Resume) CreateSuspended(GameLaunchRequest request)
    {
        if (!File.Exists(request.ExecutablePath))
        {
            throw new InvalidOperationException($"Game executable not found: {request.ExecutablePath}");
        }

        var workingDir = request.WorkingDirectory
                         ?? Path.GetDirectoryName(request.ExecutablePath)
                         ?? Environment.CurrentDirectory;

        var commandLine = new StringBuilder($"\"{request.ExecutablePath}\" {request.CommandLine}".TrimEnd());
        var envPtr = BuildEnvironmentBlock(request);

        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            var ok = CreateProcess(
                null, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT, envPtr, workingDir, ref si, out var pi);
            if (!ok)
            {
                throw new InvalidOperationException($"CreateProcess failed (Win32 {Marshal.GetLastWin32Error()}).");
            }

            var hThread = pi.hThread;
            var hProcess = pi.hProcess;
            return (pi.dwProcessId, () =>
            {
                try
                {
                    if (ResumeThread(hThread) == ResumeFailed)
                    {
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                            $"Could not resume the game (pid {pi.dwProcessId}); it stays paused.");
                    }
                }
                finally
                {
                    CloseHandle(hThread);
                    CloseHandle(hProcess);
                }
            });
        }
        finally
        {
            Marshal.FreeHGlobal(envPtr);
        }
    }

    private static IntPtr BuildEnvironmentBlock(GameLaunchRequest request)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string k && e.Value is string v) env[k] = v;
        }
        foreach (var kv in GameLauncher.BuildEnvironment(request)) env[kv.Key] = kv.Value;

        var sb = new StringBuilder();
        foreach (var kv in env) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
        sb.Append('\0');

        var bytes = Encoding.Unicode.GetBytes(sb.ToString());
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1838", Justification = "Windows-only, not verified with a char buffer yet.")]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string? lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment,
        string? lpCurrentDirectory, ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
