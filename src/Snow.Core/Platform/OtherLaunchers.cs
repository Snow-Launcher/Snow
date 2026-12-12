using System.Text.Json;

namespace Snow.Core.Platform;

public sealed record OtherLauncherGame(string Launcher, string Title, IReadOnlyList<string> Folders, string? Prefix)
{
    public bool FullyInstalled { get; init; }
}

public static class OtherLaunchers
{
    public const string Heroic = "Heroic";
    public const string Lutris = "Lutris";
    public const string Steam = "Steam";

    private const int SteamFullyInstalled = 4;

    public sealed record HeroicEntry(string AppName, string Title, string Folder);

    public static IReadOnlyList<string> HeroicConfigDirs(string home) =>
    [
        Path.Combine(home, ".config", "heroic"),
        Path.Combine(home, ".var", "app", "com.heroicgameslauncher.hgl", "config", "heroic"),
    ];

    public static IReadOnlyList<string> LutrisGameDirs(string home) =>
    [
        Path.Combine(home, ".local", "share", "lutris", "games"),
        Path.Combine(home, ".config", "lutris", "games"),
        Path.Combine(home, ".var", "app", "net.lutris.Lutris", "data", "lutris", "games"),
        Path.Combine(home, ".var", "app", "net.lutris.Lutris", "config", "lutris", "games"),
    ];

    public static IReadOnlyList<string> SteamDirs(string home) =>
    [
        Path.Combine(home, ".steam", "steam"),
        Path.Combine(home, ".steam", "root"),
        Path.Combine(home, ".local", "share", "Steam"),
        Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
        Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
    ];

    public static IReadOnlyList<OtherLauncherGame> Find(string home)
    {
        var games = new List<OtherLauncherGame>();
        foreach (var config in HeroicConfigDirs(home)) games.AddRange(FindHeroic(config));
        foreach (var dir in LutrisGameDirs(home)) games.AddRange(FindLutris(dir));
        games.AddRange(FindSteam(home));
        return games;
    }

    private static IEnumerable<OtherLauncherGame> FindSteam(string home)
    {
        var libraries = new List<string>();
        foreach (var steam in SteamDirs(home))
        {
            if (!Directory.Exists(steam)) continue;
            libraries.Add(steam);
            if (ReadText(Path.Combine(steam, "steamapps", "libraryfolders.vdf")) is { } folders) libraries.AddRange(VdfValues(folders, "path"));
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var apps in libraries.Select(l => Path.Combine(l, "steamapps")))
        {
            List<string> manifests;
            try { manifests = Directory.Exists(apps) ? Directory.EnumerateFiles(apps, "appmanifest_*.acf").ToList() : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in manifests)
                if (ReadText(file) is { } manifest && ParseSteamManifest(manifest, apps) is { } game
                    && Directory.Exists(Path.Combine(game.Folders[0], "__Installer")) && seen.Add(Path.GetFileName(file) + "|" + game.Title))
                    yield return game.Prefix is { } prefix && Directory.Exists(prefix) ? game : game with { Prefix = null };
        }
    }

    public static OtherLauncherGame? ParseSteamManifest(string manifest, string steamApps)
    {
        string? First(string key) => VdfValues(manifest, key).FirstOrDefault(v => v.Length > 0);
        if (First("appid") is not { } appId || First("installdir") is not { } folder) return null;
        if (!int.TryParse(First("StateFlags"), NumberStyles.None, CultureInfo.InvariantCulture, out var state) || (state & SteamFullyInstalled) == 0) return null;
        return new OtherLauncherGame(Steam, First("name") ?? folder, [Path.Combine(steamApps, "common", folder)],
            Path.Combine(steamApps, "compatdata", appId, "pfx")) { FullyInstalled = true };
    }

    public static IReadOnlyList<string> VdfValues(string vdf, string key) =>
        System.Text.RegularExpressions.Regex.Matches(vdf, "^\\s*\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"",
                System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal)).ToList();

    private static IEnumerable<OtherLauncherGame> FindHeroic(string config)
    {
        if (!Directory.Exists(config)) return [];
        var entries = new List<HeroicEntry>();
        entries.AddRange(ReadJson(Path.Combine(config, "sideload_apps", "library.json"), ParseHeroicSideload));
        entries.AddRange(ReadJson(Path.Combine(config, "legendaryConfig", "legendary", "installed.json"), ParseLegendaryInstalled));
        entries.AddRange(ReadJson(Path.Combine(config, "gog_store", "installed.json"), ParseGogInstalled));
        return entries.Select(e => new OtherLauncherGame(Heroic, e.Title, [e.Folder],
            ReadText(Path.Combine(config, "GamesConfig", e.AppName + ".json")) is { } settings ? ParseHeroicPrefix(settings, e.AppName) : null));
    }

    private static IEnumerable<OtherLauncherGame> FindLutris(string dir)
    {
        IEnumerable<string> files;
        try { files = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.yml").ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { files = []; }
        foreach (var file in files)
            if (ReadText(file) is { } yml && ParseLutrisGame(yml, Path.GetFileNameWithoutExtension(file)) is { } game)
                yield return game;
    }

    private static IReadOnlyList<HeroicEntry> ReadJson(string file, Func<string, IReadOnlyList<HeroicEntry>> parse)
    {
        if (ReadText(file) is not { } json) return [];
        try { return parse(json); }
        catch (JsonException) { return []; }
    }

    private static string? ReadText(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static IReadOnlyList<HeroicEntry> ParseHeroicSideload(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array) return [];
        var found = new List<HeroicEntry>();
        foreach (var game in games.EnumerateArray())
        {
            if (game.ValueKind != JsonValueKind.Object || Bool(game, "is_installed") == false) continue;
            var executable = game.TryGetProperty("install", out var install) && install.ValueKind == JsonValueKind.Object
                ? Text(install, "executable") : null;
            var folder = Text(game, "folder_name") is { } named && named.StartsWith('/') ? named : executable is null ? null : ParentOf(executable);
            if (Text(game, "app_name") is { } app && folder is not null) found.Add(new HeroicEntry(app, Text(game, "title") ?? app, folder));
        }
        return found;
    }

    public static IReadOnlyList<HeroicEntry> ParseLegendaryInstalled(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
        var found = new List<HeroicEntry>();
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            var game = entry.Value;
            if (game.ValueKind != JsonValueKind.Object || Bool(game, "is_dlc") == true) continue;
            if (Text(game, "install_path") is { } folder)
                found.Add(new HeroicEntry(Text(game, "app_name") ?? entry.Name, Text(game, "title") ?? entry.Name, folder));
        }
        return found;
    }

    public static IReadOnlyList<HeroicEntry> ParseGogInstalled(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("installed", out var installed) || installed.ValueKind != JsonValueKind.Array) return [];
        var found = new List<HeroicEntry>();
        foreach (var game in installed.EnumerateArray())
            if (game.ValueKind == JsonValueKind.Object && Text(game, "appName") is { } app && Text(game, "install_path") is { } folder)
                found.Add(new HeroicEntry(app, app, folder));
        return found;
    }

    public static string? ParseHeroicPrefix(string json, string appName)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(appName, out var settings)
                   && settings.ValueKind == JsonValueKind.Object
                ? Text(settings, "winePrefix")
                : null;
        }
        catch (JsonException) { return null; }
    }

    public static OtherLauncherGame? ParseLutrisGame(string yml, string title)
    {
        var game = YamlSection(yml, "game");
        var prefix = game.GetValueOrDefault("prefix");
        var folders = new List<string>();
        if (game.GetValueOrDefault("working_dir") is { } workingDir) folders.Add(workingDir);
        if (game.GetValueOrDefault("exe") is { } exe)
        {
            var full = exe.StartsWith('/') || prefix is null ? exe : prefix.TrimEnd('/') + "/" + exe;
            if (ParentOf(full) is { } parent && !folders.Contains(parent, StringComparer.Ordinal)) folders.Add(parent);
        }
        return folders.Count == 0 && prefix is null ? null : new OtherLauncherGame(Lutris, title, folders, prefix);
    }

    public static Dictionary<string, string> YamlSection(string yml, string section)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var inside = false;
        foreach (var raw in yml.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#')) continue;
            if (!char.IsWhiteSpace(line[0]))
            {
                inside = line.TrimEnd() == section + ":";
                continue;
            }
            if (!inside) continue;
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0) continue;
            var key = line[..colon].Trim();
            var value = Unquote(line[(colon + 1)..].Trim());
            if (key.Length > 0 && value.Length > 0) values.TryAdd(key, value);
        }
        return values;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') return value[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') return value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
        return value;
    }

    private static string? ParentOf(string path)
    {
        var slash = path.TrimEnd('/').LastIndexOf('/');
        return slash > 0 ? path[..slash] : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static bool? Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
