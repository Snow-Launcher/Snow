using System.Runtime.InteropServices;

namespace Snow.Cli;

internal static class ConsoleWindow
{
    private const int SwHide = 0;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();

    public static void HideIfOwn()
    {
        if (!OperatingSystem.IsWindows()) return;
        var window = GetConsoleWindow();
        if (window == IntPtr.Zero || GetConsoleProcessList(new uint[2], 2) > 1) return;
        ShowWindow(window, SwHide);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        FreeConsole();
    }
}
