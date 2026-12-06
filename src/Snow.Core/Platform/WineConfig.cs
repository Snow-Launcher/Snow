using System.Text.Json;

namespace Snow.Core.Platform;

public enum WineRunner
{
    Wine,
    Proton,
    Umu,
}

public sealed record WineGameOverride(WineRunner? Runner = null, string? Prefix = null, string? Proton = null, string? Wine = null);

public sealed record WineConfig
{
    public WineRunner Runner { get; init; } = WineRunner.Umu;

    public string Prefix { get; init; } = "";

    public string? Proton { get; init; }

    public string? Wine { get; init; }

    public Dictionary<string, WineGameOverride>? Games { get; init; }

    public static bool SameGame(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var known = Snow.Core.Game.KnownGames.ByAlias(a) ?? Snow.Core.Game.KnownGames.BySlug(a);
        return known is not null && (string.Equals(known.Alias, b, StringComparison.OrdinalIgnoreCase) || string.Equals(known.Slug, b, StringComparison.OrdinalIgnoreCase));
    }

    public static string? GameKey(IEnumerable<string>? keys, string gameId) => keys?.FirstOrDefault(k => SameGame(k, gameId));

    public static WineGameOverride? OverrideOf(IReadOnlyDictionary<string, WineGameOverride>? games, string gameId) =>
        games is not null && GameKey(games.Keys, gameId) is { } key ? games[key] : null;

    public WineConfig ForGame(string? gameId)
    {
        if (gameId is null || OverrideOf(Games, gameId) is not { } o) return this;
        var runner = o.Runner ?? Runner;
        return this with
        {
            Runner = runner,
            Prefix = o.Prefix is { Length: > 0 } p ? ExpandHome(p) : runner != Runner ? DefaultPrefix(runner) : Prefix,
            Proton = o.Proton is { Length: > 0 } proton ? ExpandHome(proton) : Proton,
            Wine = o.Wine ?? Wine,
            Games = null,
        };
    }

    public IReadOnlyList<string> KnownPrefixes() => KnownPrefixes(GamesLayout.Current);

    public IReadOnlyList<string> KnownPrefixes(GamesLayout layout) =>
        new[] { Prefix }
            .Concat(Enum.GetValues<WineRunner>().Select(layout.DefaultPrefix))
            .Concat(layout.OldPrefixesInUse())
            .Concat((Games ?? new()).Keys.Select(id => ForGame(id).Prefix))
            .Where(p => p.Length > 0)
            .Select(p => Path.TrimEndingDirectorySeparator(p))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "wine.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static WineConfig Load() => Load(FilePath, Environment.GetEnvironmentVariable);

    public static WineConfig Load(string path, Func<string, string?> environment)
    {
        var config = LoadSaved(path) ?? new WineConfig();
        var overrides = WineEnvironmentOverrides.From(environment);

        if (overrides.Runner is { } runnerVariable && TryParseRunner(environment(runnerVariable)!, out var runner))
            config = config with { Runner = runner };
        if (overrides.Prefix is { } prefixVariable)
            config = config with { Prefix = environment(prefixVariable)! };
        if (overrides.Proton is { } protonVariable)
            config = config with { Proton = environment(protonVariable) };
        if (overrides.Wine is { } wineVariable)
            config = config with { Wine = environment(wineVariable) };

        if (string.IsNullOrWhiteSpace(config.Prefix)) config = config with { Prefix = DefaultPrefix(config.Runner) };
        return config with { Prefix = ExpandHome(config.Prefix), Proton = config.Proton is null ? null : ExpandHome(config.Proton) };
    }

    public static WineConfig? LoadSaved() => LoadSaved(FilePath);

    public static WineConfig? LoadSaved(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<WineConfig>(File.ReadAllText(path), Json)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }

    public void Save() => Save(FilePath);

    public void Save(string path)
    {
        Snow.Core.IO.AtomicFile.WriteAllText(path, ToJson());
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static bool TryParseRunner(string value, out WineRunner runner) =>
        Enum.TryParse(value.Replace("-run", ""), ignoreCase: true, out runner) && Enum.IsDefined(runner)
        && !char.IsDigit(value.TrimStart()[0]);

    public static string DefaultPrefix(WineRunner runner) => GamesLayout.Current.DefaultPrefix(runner);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string ExpandHome(string path) =>
        path == "~" ? Home : path.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(Home, path[2..]) : Path.GetFullPath(path);
}

public sealed record WineEnvironmentOverrides(string? Runner, string? Prefix, string? Proton, string? Wine)
{
    public static WineEnvironmentOverrides From(Func<string, string?> environment)
    {
        string? Set(string name) => environment(name) is { Length: > 0 } ? name : null;
        var runner = Set("SNOW_RUNNER") is { } r && WineConfig.TryParseRunner(environment(r)!, out _) ? r : null;
        return new WineEnvironmentOverrides(runner, Set("SNOW_WINEPREFIX") ?? Set("WINEPREFIX"), Set("SNOW_PROTON"), Set("SNOW_WINE"));
    }

    public bool Any => Runner is not null || Prefix is not null || Proton is not null || Wine is not null;
}
