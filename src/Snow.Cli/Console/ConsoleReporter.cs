namespace Snow.Cli;

internal sealed class ConsoleReporter : IReporter
{
    public static readonly ConsoleReporter Instance = new();
    internal static readonly object Gate = new();
    internal static bool ProgressLineOpen;

    public void Info(string message) { lock (Gate) { EndProgressLine(); Console.WriteLine(message); } }
    public void Warn(string message) { lock (Gate) { EndProgressLine(); Console.Error.WriteLine(message); } }

    private static void EndProgressLine()
    {
        if (!ProgressLineOpen) return;
        Console.WriteLine();
        ProgressLineOpen = false;
    }
}

internal sealed class QuietReporter : IReporter
{
    public void Info(string message) { if (message != "(handed to the running Snow)") Console.WriteLine(message); }
    public void Warn(string message) => Console.Error.WriteLine(message);
}
