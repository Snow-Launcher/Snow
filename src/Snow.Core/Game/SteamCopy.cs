using System.Text.Json;

namespace Snow.Core.Game;

public static class SteamCopy
{
    public const string AppIdFile = "steam_appid.txt";

    private static readonly char[] Padding = [' ', '\t', '\r', '\n', '\0', '﻿'];

    private static readonly Lock Gate = new();

    private static string KnownFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "steam-games.json");

    public static string? AppId(string installDir)
    {
        try
        {
            var file = Path.Combine(installDir, AppIdFile);
            return File.Exists(file) && Parse(File.ReadAllText(file)) is { Length: > 0 } id ? id : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static string Parse(string content) => content.Trim(Padding);

    public sealed record Known(string Game, string Dir);

    public static Known? KnownGame(string steamAppId)
    {
        lock (Gate) return Load().GetValueOrDefault(steamAppId);
    }

    public static void Remember(string steamAppId, string gameId, string installDir)
    {
        lock (Gate)
        {
            var known = Load();
            var entry = new Known(gameId, installDir);
            if (known.GetValueOrDefault(steamAppId) == entry) return;
            known[steamAppId] = entry;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(KnownFile)!);
                Snow.Core.IO.AtomicFile.WriteAllText(KnownFile, JsonSerializer.Serialize(known));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static Dictionary<string, Known> Load()
    {
        try
        {
            if (File.Exists(KnownFile) && JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(KnownFile)) is { } known)
                return known;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new Dictionary<string, Known>();
    }
}
