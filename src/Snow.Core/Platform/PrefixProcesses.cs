namespace Snow.Core.Platform;

public sealed record PrefixUse(IReadOnlyList<string> Programs, IReadOnlyList<int> Leftovers, bool GameItself)
{
    public bool IsFree => Programs.Count == 0 && Leftovers.Count == 0;
}

public static class PrefixProcesses
{
    public static PrefixUse Inspect(string prefix, string? gameDir)
    {
        var self = Environment.ProcessId;
        var found = PrefixReset.ProcessesUsing(prefix).Where(pid => pid != self)
            .Select(pid => (pid, GameProcesses.ReadArgv0(pid)));
        return Classify(found, gameDir, image => Wine.ToHostPath(image));
    }

    public static PrefixUse Classify(IEnumerable<(int Pid, string? Image)> processes, string? gameDir, Func<string, string?> toHost)
    {
        var programs = new List<string>();
        var leftovers = new List<int>();
        var gameItself = false;
        foreach (var (pid, image) in processes)
        {
            if (image is null) continue;
            if (!IsProgram(image)) { leftovers.Add(pid); continue; }
            if (gameDir is not null && toHost(image) is { } host && Battlelog.GameLauncher.IsGameImage(host, gameDir)) gameItself = true;
            var name = FileName(image);
            if (!programs.Contains(name, StringComparer.OrdinalIgnoreCase)) programs.Add(name);
        }
        return programs.Count > 0 ? new PrefixUse(programs, [], gameItself) : new PrefixUse([], leftovers, false);
    }

    public static bool IsProgram(string image)
    {
        if (!image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || image.IndexOfAny(['\\', '/']) < 0) return false;
        var path = image.Replace('/', '\\');
        if (path.Contains(@":\windows\", StringComparison.OrdinalIgnoreCase) || ProtonFolders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase))) return false;
        return !FileName(image).StartsWith("snow-", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<int> Named(string prefix, string fileName)
    {
        var self = Environment.ProcessId;
        return PrefixReset.ProcessesUsing(prefix).Where(pid => pid != self)
            .Where(pid => GameProcesses.ReadArgv0(pid) is { } image && FileName(image).Equals(fileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static int Stop(IReadOnlyList<int> pids)
    {
        var stopped = 0;
        foreach (var pid in pids)
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(pid);
                process.Kill();
                stopped++;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return stopped;
    }

    private static readonly string[] ProtonFolders = [@"\compatibilitytools.d\", @"\steamapps\common\Proton", @"\umu\"];

    private static string FileName(string image) => image[(image.LastIndexOfAny(['\\', '/']) + 1)..];
}
