using System.Diagnostics;
using System.Text;

namespace Snow.Core.Platform;

public static class GameProcesses
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, char[] exeName, ref int size);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, IntPtr buffer, int length, out int needed);

    private const int ProcessCommandLineInformation = 60;

    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static int CloseWindowsUnder(string installDir, IReadOnlyCollection<int>? except = null)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(installDir)) return 0;
        var root = Path.GetFullPath(installDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var pids = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
                if (ImagePathLimited(p.Id) is { } path && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) pids.Add(p.Id);
        }
        if (except is not null) pids.ExceptWith(except);
        if (pids.Count == 0) return 0;
        var closed = 0;
        EnumWindows((window, _) =>
        {
            if (GetWindowThreadProcessId(window, out var pid) != 0 && pids.Contains(pid) && IsWindowVisible(window) && PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero)) closed++;
            return true;
        }, IntPtr.Zero);
        return closed;
    }

    internal static string? ImagePathLimited(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally { CloseHandle(handle); }
    }

    public static List<Process> Find(string processName)
    {
        if (string.IsNullOrEmpty(processName)) return new();
        if (OperatingSystem.IsWindows())
        {
            try { return Process.GetProcessesByName(processName).ToList(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { return new(); }
        }

        var matches = new List<Process>();
        foreach (var (pid, image) in WineImages())
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(WindowsFileName(image)), processName, StringComparison.OrdinalIgnoreCase))
                continue;
            try { matches.Add(Process.GetProcessById(pid)); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        }
        return matches;
    }

    public static bool IsRunning(string processName)
    {
        var ps = Find(processName);
        foreach (var p in ps) p.Dispose();
        return ps.Count > 0;
    }

    public static bool IsEaAppRunning() => IsRunning("EADesktop") || IsRunning("Origin");

    public static string? ImagePath(Process process)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return process.MainModule?.FileName;
            var image = ReadArgv0(process.Id);
            return image is null ? null : Wine.ToHostPath(image);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException
            or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static IEnumerable<string> RunningImagePaths() => RunningImages().Select(r => r.Path);

    public static List<int> PidsUnder(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return new();
        var root = Path.GetFullPath(installDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return RunningImages().Where(r => r.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)).Select(r => r.Pid).Distinct().ToList();
    }

    public static int TerminateUnder(string installDir, bool force, IReadOnlyCollection<int>? except = null)
    {
        var stopped = 0;
        foreach (var pid in PidsUnder(installDir).Except(except ?? []))
        {
            if (!OperatingSystem.IsWindows() && !force) { if (SendSignal(pid, SigTerm) == 0) stopped++; continue; }
            try { using var p = Process.GetProcessById(pid); p.Kill(); stopped++; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        return stopped;
    }

    private const int SigTerm = 15;

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int pid, int signal);

    private static IEnumerable<(int Pid, string Path)> RunningImages()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var p in Process.GetProcesses())
            {
                string? path = null;
                var pid = p.Id;
                try { path = ImagePathLimited(pid) ?? p.MainModule?.FileName; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                finally { p.Dispose(); }
                if (path is not null) yield return (pid, path);
            }
            yield break;
        }

        foreach (var (pid, image) in WineImages())
        {
            if (WindowsFileName(image) == image)
            {
                string? cwd = null;
                try { cwd = new DirectoryInfo($"/proc/{pid}/cwd").ResolveLinkTarget(returnFinalTarget: true)?.FullName; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (cwd is not null) yield return (pid, Path.Combine(cwd, image));
                continue;
            }
            if (Wine.ToHostPath(image) is { } host) yield return (pid, host);
        }
    }

    public static async Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        while (Directory.Exists($"/proc/{process.Id}"))
        {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }
    }

    private static IEnumerable<(int Pid, string Image)> WineImages()
    {
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories("/proc"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var dir in dirs)
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
            var image = ReadArgv0(pid);
            if (image is not null && image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) yield return (pid, image);
        }
    }

    public static string? CommandLine(Process process)
    {
        if (OperatingSystem.IsWindows()) return WindowsCommandLineOf(process.Id);
        try { return Encoding.UTF8.GetString(File.ReadAllBytes($"/proc/{process.Id}/cmdline")).Replace('\0', ' ').Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? WindowsCommandLineOf(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        var buffer = IntPtr.Zero;
        try
        {
            _ = NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out var needed);
            if (needed <= 0) return null;
            buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(needed);
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, needed, out _) != 0) return null;
            var bytes = (ushort)System.Runtime.InteropServices.Marshal.ReadInt16(buffer);
            var text = System.Runtime.InteropServices.Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return text == IntPtr.Zero ? null : System.Runtime.InteropServices.Marshal.PtrToStringUni(text, bytes / 2);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }

    public static string? ReadArgv0(int pid)
    {
        try
        {
            var bytes = File.ReadAllBytes($"/proc/{pid}/cmdline");
            var end = Array.IndexOf(bytes, (byte)0);
            return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static readonly System.Buffers.SearchValues<char> PathSeparators = System.Buffers.SearchValues.Create("\\/");
    private static string WindowsFileName(string path) => path[(path.AsSpan().LastIndexOfAny(PathSeparators) + 1)..];
}
