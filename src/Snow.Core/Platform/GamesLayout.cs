namespace Snow.Core.Platform;

public sealed class GamesLayout(string home, Func<string, bool> exists)
{
    public static GamesLayout Current => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        path => File.Exists(path) || Directory.Exists(path));

    public string Root => Path.Combine(home, "Games", "Snow");

    public bool RootIsOldPrefix => exists(Path.Combine(Root, "system.reg")) && !exists(Path.Combine(Root, "Prefixes"));

    public string PrefixesDir => RootIsOldPrefix ? Path.Combine(home, "Games", "Snow-Prefixes") : Path.Combine(Root, "Prefixes");

    public string? GamesDir => exists(Path.Combine(Root, "system.reg")) ? null : Root;

    public string GamePrefix(string gameId) => Path.Combine(PrefixesDir, gameId);

    public string NewPrefix(WineRunner runner) => Path.Combine(Path.Combine(Root, "Prefixes"), RunnerFolder(runner));

    public string OldPrefix(WineRunner runner) => runner switch
    {
        WineRunner.Proton => Path.Combine(home, "Games", "Snow-Proton", "pfx"),
        WineRunner.Umu => Path.Combine(home, "Games", "Snow-umu"),
        _ => Root,
    };

    public string DefaultPrefix(WineRunner runner)
    {
        var old = OldPrefix(runner);
        if (RootIsOldPrefix) return old;
        var current = NewPrefix(runner);
        return !exists(current) && OldPrefixExists(runner) ? old : current;
    }

    public IEnumerable<string> OldPrefixesInUse() =>
        Enum.GetValues<WineRunner>().Where(OldPrefixExists).Select(OldPrefix);

    private bool OldPrefixExists(WineRunner runner) => runner == WineRunner.Wine
        ? exists(Path.Combine(Root, "system.reg"))
        : exists(OldPrefix(runner));

    public static string RunnerFolder(WineRunner runner) => runner switch
    {
        WineRunner.Proton => "proton",
        WineRunner.Umu => "umu",
        _ => "wine",
    };
}
