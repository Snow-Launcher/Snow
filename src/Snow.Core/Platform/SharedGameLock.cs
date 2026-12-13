using System.Runtime.Versioning;
using System.Text;

namespace Snow.Core.Platform;

public static class SharedGameLock
{
    public const string Name = @"Global\{5C009BF0-B353-4fc3-A37D-CC14511238AC}_Instance_Mutex";

    private const int BlockSize = 1 << 20;

    private static readonly (string Process, string Name)[] Holders =
    [
        ("bf3", "Battlefield 3"),
        ("bfh", "Battlefield Hardline"),
        ("bf2042", "Battlefield 2042"),
        ("starwarsbattlefrontii", "Star Wars Battlefront II"),
        ("vu", "Venice Unleashed"),
    ];

    public static string? HeldByOtherThan(string executablePath)
    {
        if (!OperatingSystem.IsWindows() || !IsHeld(Name) || !Uses(executablePath)) return null;
        return Holder(GameProcesses.IsRunning);
    }

    internal static string Holder(Func<string, bool> isRunning) =>
        Holders.FirstOrDefault(h => isRunning(h.Process)).Name ?? "another Battlefield or Battlefront game";

    [SupportedOSPlatform("windows")]
    internal static bool IsHeld(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var held)) return false;
            held.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    internal static bool Uses(string executablePath)
    {
        var wanted = Encoding.ASCII.GetBytes(Name);
        try
        {
            using var file = new FileStream(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[BlockSize + wanted.Length];
            var kept = 0;
            while (file.Read(buffer, kept, buffer.Length - kept) is > 0 and var read)
            {
                var filled = buffer.AsSpan(0, kept + read);
                if (filled.IndexOf(wanted) >= 0) return true;
                kept = Math.Min(wanted.Length - 1, filled.Length);
                filled[^kept..].CopyTo(buffer);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }
}
