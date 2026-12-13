using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Snow.Core.Battlelog;

namespace Snow.Core.Platform;

public sealed class LeftStandIns(string installDir)
{
    private readonly Dictionary<int, DateTime> _startedByTheGame = [];

    public void Note()
    {
        if (OperatingSystem.IsWindows()) Note(id => GameProcesses.ImagePathLimited(id) is { } path && GameLauncher.IsGameImage(path, installDir));
    }

    [SupportedOSPlatform("windows")]
    internal void Note(Func<int, bool> isTheGame)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(EaClientStandIn.Program)))
        {
            using (process)
            {
                try
                {
                    if (!_startedByTheGame.ContainsKey(process.Id) && ParentId(process) is { } parent && isTheGame(parent))
                        _startedByTheGame[process.Id] = process.StartTime;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            }
        }
    }

    public int Close()
    {
        var closed = 0;
        foreach (var (id, started) in _startedByTheGame)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.StartTime != started) continue;
                process.Kill();
                closed++;
            }
            catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException) { }
        }
        _startedByTheGame.Clear();
        return closed;
    }

    [SupportedOSPlatform("windows")]
    private static int? ParentId(Process process)
    {
        var info = new BasicInformation();
        return NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInformation>(), out _) == 0 ? info.ParentId.ToInt32() : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr Peb;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr Id;
        public IntPtr ParentId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int kind, ref BasicInformation info, int length, out int written);
}
