namespace Snow.Core.Platform;

public sealed class WineSetup(string path, Func<string, string?> environment)
{
    public WineSetup() : this(WineConfig.FilePath, Environment.GetEnvironmentVariable) { }

    public string FilePath => path;

    public WineConfig Saved => WineConfig.LoadSaved(path) ?? new WineConfig();

    public WineSetup Preview(string file)
    {
        if (File.Exists(path)) File.Copy(path, file, overwrite: true);
        else File.Delete(file);
        return new WineSetup(file, environment);
    }

    public WineConfig Effective(string? gameId = null) => WineConfig.Load(path, environment).ForGame(gameId);

    public WineConfig AsSaved(string? gameId = null) => WineConfig.Load(path, _ => null).ForGame(gameId);

    public WineEnvironmentOverrides EnvironmentOverrides => WineEnvironmentOverrides.From(environment);

    public WineGameOverride? OverrideFor(string gameId) =>
        WineConfig.OverrideOf(Saved.Games, gameId);

    public bool ChangeGeneral(Func<WineConfig, WineConfig> change)
    {
        var before = Saved;
        return Store(before, change(before));
    }

    public bool ChangeGame(string gameId, Func<WineGameOverride, WineGameOverride> change)
    {
        var before = Saved;
        var games = GamesOf(before);
        var key = WineConfig.GameKey(games.Keys, gameId) ?? gameId;
        games[key] = change(games.GetValueOrDefault(key) ?? new WineGameOverride());
        return Store(before, before with { Games = games });
    }

    public bool SetGame(string gameId, WineRunner runner, string? prefix, string? proton) =>
        ChangeGame(gameId, o => o with { Runner = runner, Prefix = prefix, Proton = proton });

    public bool UseGeneral(string gameId)
    {
        var before = Saved;
        var games = GamesOf(before);
        foreach (var key in games.Keys.Where(k => WineConfig.SameGame(k, gameId)).ToList()) games.Remove(key);
        return Store(before, before with { Games = games.Count > 0 ? games : null });
    }

    private static Dictionary<string, WineGameOverride> GamesOf(WineConfig config) =>
        new(config.Games ?? new Dictionary<string, WineGameOverride>(), StringComparer.OrdinalIgnoreCase);

    private bool Store(WineConfig before, WineConfig after)
    {
        if (before.ToJson() == after.ToJson()) return false;
        after.Save(path);
        return true;
    }
}
