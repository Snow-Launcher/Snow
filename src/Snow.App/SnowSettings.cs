using Snow.Core.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snow.App;

public enum PresenceMode
{
    Online,
    Invisible,
    Off,
    Away,
}

public enum Appearance { System, Light, Dark }

public enum ServersInSidebar { Automatic, Show, Hide }

public sealed record SnowSettings
{
    public bool Battlelog { get; init; } = true;

    public PresenceMode Presence { get; init; } = PresenceMode.Online;

    public bool ShareServer { get; init; } = true;

    public Appearance Appearance { get; init; } = Appearance.System;

    public bool StartAtLogin { get; init; } = true;

    public bool StartAtLoginApplied { get; init; }

    public bool Gravatar { get; init; }

    public bool PingHintDismissed { get; init; }

    public bool EaStubHintDismissed { get; init; }

    public string? GamesDir { get; init; }

    public bool UpdateCheck { get; init; } = true;

    public string? SiteOrigin { get; init; }

    public const string DefaultSiteOrigin = "https://snow-launcher.github.io";

    public bool SelfUpdate { get; init; } = true;

    public long DownloadLimit { get; init; }

    public long DownloadLimitPlaying { get; init; }

    public long DownloadLimitFor(bool playing) => playing && DownloadLimitPlaying > 0 ? DownloadLimitPlaying : DownloadLimit;

    public bool Discord { get; init; } = true;

    public bool CloudSaves { get; init; } = true;

    public bool EaPlayInLibrary { get; init; }

    public bool Debug { get; init; }

    public List<string> CloudSavesOff { get; init; } = new();

    public bool Notifications { get; init; } = true;

    public List<string> NotificationsOff { get; init; } = new();

    public bool AutoUpdate { get; init; }

    public string? Language { get; init; }

    public bool SteamLaunch { get; init; } = true;

    public Dictionary<string, bool> SteamLaunchGames { get; init; } = new();

    public bool LaunchViaSteam(string gameId) =>
        SteamLaunchGames.TryGetValue(gameId, out var own) ? own : SteamLaunch;

    public Dictionary<string, List<LaunchProfile>> LaunchProfiles { get; init; } = new();

    public Dictionary<string, string> DefaultLaunchProfiles { get; init; } = new();

    public bool FriendsPanel { get; init; } = true;
    public List<string> FoldedFriendSections { get; init; } = new();

    public bool MessagesFromFriendsOnly { get; init; }
    public List<string> MessagedPlayers { get; init; } = new();
    public Dictionary<string, DateTimeOffset> ClosedChats { get; init; } = new();

    public ServersInSidebar ServersInSidebar { get; init; } = ServersInSidebar.Automatic;
    public List<string> FavoriteFriends { get; init; } = new();
    public double? ServerListWidth { get; init; }

    [JsonPropertyName("serverFilter")]
    public SharedServerFilter? ServerFilterForAllGames { get; init; }
    public Dictionary<string, ServerListFilter> ServerFilters { get; init; } = new();
    public List<string>? ServerGames { get; init; }
    public Dictionary<string, string> GameLanguages { get; init; } = new();

    public (string Locale, string Source) WantedLanguage(string gameId) =>
        GameLanguages.TryGetValue(gameId, out var own) ? (own, "set for this game")
        : Language is { } chosen ? (chosen, "your default")
        : (Snow.Core.Game.GameLanguage.SystemLocale(), "the system's");

    public string LanguageFor(Snow.Core.Game.GameProfile profile, string installDir) =>
        Snow.Core.Game.GameLanguage.Choose(LanguageSource(profile).Locale, Snow.Core.Game.GameLanguage.Installed(installDir));

    public (string Locale, string Source) LanguageSource(Snow.Core.Game.GameProfile profile) =>
        GameLanguages.TryGetValue(profile.Id, out var own) ? (own, "set for this game")
        : Snow.Core.Game.GameLanguage.Current(profile) is { } current ? (current, "the game's setting")
        : WantedLanguage(profile.Id);

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "Snow", "settings.json");
}

public interface ISettingsStore
{
    string FilePath { get; }

    SnowSettings Load();

    void Save(SnowSettings settings);

    void Update(Func<SnowSettings, SnowSettings> change) => Save(change(Load()));
}

public sealed class SettingsStore(string filePath) : ISettingsStore
{
    private const int ReadAttempts = 20;
    private static readonly TimeSpan ReadPause = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LockPause = TimeSpan.FromMilliseconds(20);

    public SettingsStore() : this(SnowSettings.DefaultFilePath) { }

    public string FilePath => filePath;

    public string DamagedCopyPath => filePath + ".bad";

    public SnowSettings Load() => Parse(ReadText(orNothing: true)) ?? new();

    public void Save(SnowSettings settings)
    {
        using var held = Lock();
        Write(settings);
    }

    public void Update(Func<SnowSettings, SnowSettings> change)
    {
        using var held = Lock();
        Write(change(Parse(ReadText(orNothing: false)) ?? new()));
    }

    private string? ReadText(bool orNothing)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.Exists(filePath) ? File.ReadAllText(filePath) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < ReadAttempts)
            {
                Thread.Sleep(ReadPause);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && orNothing)
            {
                return null;
            }
        }
    }

    private static SnowSettings? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonSerializer.Deserialize<SnowSettings>(text, SnowSettings.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Write(SnowSettings settings)
    {
        KeepDamagedFile();
        AtomicFile.WriteAllText(filePath, JsonSerializer.Serialize(settings, SnowSettings.Json));
    }

    private void KeepDamagedFile()
    {
        if (ReadText(orNothing: true) is not { } text || string.IsNullOrWhiteSpace(text) || Parse(text) is not null) return;
        AtomicFile.WriteAllText(DamagedCopyPath, text);
    }

    private FileStream? Lock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        var deadline = DateTime.UtcNow + LockWait;
        while (true)
        {
            try
            {
                return new FileStream(filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(LockPause);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
