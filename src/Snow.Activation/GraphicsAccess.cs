using System.Runtime.InteropServices;
using System.Text;

namespace Snow.Activation;

public static class GraphicsAccess
{
    private const string Devices = "/dev/dri";
    private const int ReadAndWrite = 6;

    public static string BlockedCards() => OperatingSystem.IsLinux() ? BlockedCards(Devices, CanOpen) : "";

    internal static string BlockedCards(string devices, Func<string, bool> canOpen) =>
        !Directory.Exists(devices) ? "" : string.Join(",", Directory.EnumerateFileSystemEntries(devices, "renderD*")
            .Where(node => !canOpen(node))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal));

    private static bool CanOpen(string device) => Access(Encoding.UTF8.GetBytes(device + "\0"), ReadAndWrite) == 0;

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    private static extern int Access(byte[] path, int mode);
}
