using Snow.App;
using Snow.Content.Social.Presence;
using Snow.Core.Game;
using Snow.LocalServer.Lsx;
using Xunit;

namespace Snow.Core.Tests;

public class PlayStateTests
{
    private static GameProfile Game(string id) => new(id, $"Battlefield {id}™", "x.exe", "k", "k2", "v", "1", "pipe", "proc");

    [Fact]
    public void ANewGameClearsTheServerAndTheGamesPresence()
    {
        var play = new PlayState();
        play.Start(Game("bf4"));
        play.ReportServer(new SnowPlay("bf4", "guid-1", "Locker"));
        play.ReportGamePresence(new LsxPresence("INGAME", "Conquest"));

        play.Start(Game("bf3"));

        Assert.Null(play.Server);
        Assert.Null(play.GamePresence);
    }

    [Fact]
    public void TheSameGameStartedAgainKeepsItsServer()
    {
        var bf4 = Game("bf4");
        var play = new PlayState();
        play.Start(bf4);
        play.ReportServer(new SnowPlay("bf4", "guid-1", "Locker"));
        var changes = new List<PlayChange>();
        play.Changed += changes.Add;

        play.Start(bf4);

        Assert.Equal("guid-1", play.Server?.Server);
        Assert.Equal([PlayChange.SameGame], changes);
    }

    [Fact]
    public void StoppingAGameThatIsNoLongerPlayedChangesNothing()
    {
        var bf3 = Game("bf3");
        var bf4 = Game("bf4");
        var play = new PlayState();
        play.Start(bf3);
        play.Start(bf4);

        play.Stop(bf3);

        Assert.Same(bf4, play.Game);
        play.Stop(bf4);
        Assert.Null(play.Game);
    }

    [Fact]
    public void EventsComeInOrderGameServerThenChanged()
    {
        var play = new PlayState();
        play.Start(Game("bf4"));
        play.ReportServer(new SnowPlay("bf4", "guid-1", null));
        var seen = new List<string>();
        play.GameChanged += g => seen.Add($"game:{g?.Id}");
        play.ServerChanged += s => seen.Add($"server:{s?.Server}");
        play.Changed += c => seen.Add($"changed:{c}");

        play.Start(Game("bf3"));

        Assert.Equal(["game:bf3", "server:", "changed:NewGame"], seen);
    }

    [Fact]
    public void TwoGamesRunSideBySideEachWithItsServer()
    {
        var bf3 = Game("bf3");
        var bf4 = Game("bf4");
        var play = new PlayState();
        play.Start(bf3);
        play.ReportServer(new SnowPlay("bf3", "guid-3", "Metro"));
        play.Start(bf4);
        play.ReportServer(new SnowPlay("bf4", "guid-4", "Locker"));

        Assert.Equal(["bf3", "bf4"], play.Sessions.Select(r => r.Game.Id));
        Assert.Equal("guid-3", play.Sessions[0].Server?.Server);
        Assert.Equal("guid-4", play.Server?.Server);

        play.Stop(bf4);
        Assert.Same(bf3, play.Game);
        Assert.Equal("guid-3", play.Server?.Server);
    }

    [Fact]
    public void TheGameYouPlayCanBecomeTheMainOne()
    {
        var bf3 = Game("bf3");
        var play = new PlayState();
        play.Start(bf3);
        play.ReportServer(new SnowPlay("bf3", "guid-3", "Metro"));
        play.Start(Game("bf4"));

        Assert.True(play.Activate("bf3"));
        Assert.Same(bf3, play.Game);
        Assert.Equal("guid-3", play.Server?.Server);
        Assert.False(play.Activate("bf3"));
        Assert.False(play.Activate("bfh"));
    }

    [Fact]
    public void AServerReportedBeforeItsGameStartsIsKeptForIt()
    {
        var play = new PlayState();
        play.Start(Game("bf3"));
        Assert.True(play.ReportServer(new SnowPlay("bf4", "guid-4", "Locker")));
        Assert.Null(play.Server);

        play.Start(Game("bf4"));
        Assert.Equal("guid-4", play.Server?.Server);
    }

    [Fact]
    public void TheSameServerIsntReportedTwice()
    {
        var play = new PlayState();
        var server = new SnowPlay("bf4", "guid-1", "Locker");
        Assert.True(play.ReportServer(server));
        Assert.False(play.ReportServer(server));
        Assert.True(play.ReportServer(null));
    }

    [Fact]
    public void AGamesPresenceCountsOnlyWhileItPlaysAndWhenItsNew()
    {
        var play = new PlayState();
        Assert.False(play.ReportGamePresence(new LsxPresence("INGAME", "Conquest")));
        play.Start(Game("bf4"));
        Assert.True(play.ReportGamePresence(new LsxPresence("INGAME", "Conquest")));
        Assert.False(play.ReportGamePresence(new LsxPresence("INGAME", "Conquest")));
        Assert.True(play.ReportGamePresence(new LsxPresence("INGAME", "Rush")));
    }
}

public class HostPartsTests
{
    [Theory]
    [InlineData("ConquestLarge", "Conquest Large")]
    [InlineData("TeamDeathMatch0", "Team Death Match 0")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void ModesReadAsWords(string? camel, string? words) => Assert.Equal(words, DiscordStatusUpdater.Words(camel));

    [Fact]
    public void BattlelogTokensNeverReachTheLog()
    {
        var token = new string('a', 64);
        var redacted = BattlelogLauncher.RedactCmd($"-requestState State_ConnectToGameId -gameId 123 -authCode {token} -role soldier");
        Assert.DoesNotContain(token, redacted);
        Assert.Contains("-gameId 123", redacted);
        Assert.Contains("-role soldier", redacted);
    }

    [Fact]
    public void FriendsPresenceAsLsxStatesIt()
    {
        static FriendPresence P(BasicPresence basic, string? offer = null) => new("pd", basic, offer is null ? null : "BF4", offer, 0, null, DateTimeOffset.Now);
        Assert.Equal("INGAME", LsxPresenceBridge.ToLsx(P(BasicPresence.Online, "OFB-EAST:1")).Presence);
        Assert.Equal("ONLINE", LsxPresenceBridge.ToLsx(P(BasicPresence.Online)).Presence);
        Assert.Equal("BUSY", LsxPresenceBridge.ToLsx(P(BasicPresence.DoNotDisturb)).Presence);
        Assert.Equal("IDLE", LsxPresenceBridge.ToLsx(P(BasicPresence.Away)).Presence);
        Assert.Equal("OFFLINE", LsxPresenceBridge.ToLsx(null).Presence);
    }

    [Fact]
    public void StatusNamesDropTrademarks() =>
        Assert.Equal("Battlefield 4", PresenceConnection.StatusName(new GameProfile("bf4", "Battlefield 4™", "", "", "", "", "", "", "")));
}

public class LaunchPartsTests
{
    [Theory]
    [InlineData("-webMode SP -Online.Backend x", "Campaign")]
    [InlineData("-webMode COOP", "Co-op")]
    [InlineData("-webMode MP", null)]
    [InlineData(null, null)]
    public void ActivityComesFromTheStartLine(string? commandLine, string? activity) => Assert.Equal(activity, LaunchService.ActivityOf(commandLine));

    [Fact]
    public void TheActivityIsKnownWhenTheStartIsAnnounced()
    {
        var store = new Snow.Core.Auth.AccountStore(Path.Combine(Path.GetTempPath(), "snow-tests", Guid.NewGuid().ToString("N")));
        var session = new SnowSession(store, new Snow.Core.Auth.OAuthOptions());
        var wine = new FakeWine();
        var settings = TempSettings.Create();
        var locator = new InstallLocator(wine, new FakeRegistry());
        var tools = new LaunchTools(wine, locator, new PrefixSetup(wine), new LaunchLanguage(wine, settings), new LaunchProfiles(settings),
            new LsxAccountFactory(locator, settings), settings);
        var context = new LaunchContext(session, new GameResolver(session), new CloudSaves(session, wine, settings), tools, sharedLsx: null);
        string? seen = "unset";
        context.GameStarted += (_, _) => seen = context.LastActivity;

        context.RaiseStarted(new GameProfile("bf3", "Battlefield 3", "", "", "", "", "", "", ""), "/games/bf3", "Campaign");

        Assert.Equal("Campaign", seen);
    }
}

public class InjectedWineTests
{
    [Fact]
    public async Task CloudSavesWorkInTheGamesWineScope()
    {
        var store = new Snow.Core.Auth.AccountStore(Path.Combine(Path.GetTempPath(), "snow-tests", Guid.NewGuid().ToString("N")));
        var wine = new FakeWine();
        var cloud = new CloudSaves(new SnowSession(store, new Snow.Core.Auth.OAuthOptions()), wine, TempSettings.Create());

        var status = await cloud.StatusAsync(new GameProfile("bf4", "Battlefield 4", "", "", "", "", "", "", ""));

        Assert.Null(status);
        Assert.Equal(1, wine.Scopes);
    }
}

internal sealed class FakeWine : Snow.Core.Platform.IWineEnvironment
{
    public int Scopes { get; private set; }
    public bool IsNeeded { get; init; }
    public string Prefix { get; init; } = "/fake/prefix";
    public string GeneralPrefix => "/fake/prefix";
    public IReadOnlyList<string> OtherPrefixes { get; init; } = [];
    public IReadOnlyList<Snow.Core.Platform.OtherLauncherGame> OtherLauncherGames { get; init; } = [];
    public string DriveC => Path.Combine(Prefix, "drive_c");
    public string? GamesRoot { get; init; }
    public Snow.Core.Platform.WineRunner Runner => Snow.Core.Platform.WineRunner.Wine;
    public bool PrefixExists => true;
    public bool Is64BitPrefix => true;
    public bool EnsurePrefix() => true;
    public System.Diagnostics.ProcessStartInfo StartInfo(string exePath, string commandLine, string workingDirectory) =>
        throw new InvalidOperationException("A test starts nothing.");
    public IDisposable ForGame(string? gameId) { Scopes++; return new Scope(); }
    public string LocalAppData() => "/fake/prefix/drive_c/users/test/AppData/Local";
    public string ToWindowsPath(string hostPath) =>
        OperatingSystem.IsWindows() ? hostPath : "Z:" + hostPath.Replace('/', '\\');
    public string? ToHostPath(string windowsPath) =>
        OperatingSystem.IsWindows() ? (Path.IsPathFullyQualified(windowsPath) ? windowsPath : null)
        : windowsPath.StartsWith('/') ? windowsPath
        : windowsPath.StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? windowsPath[2..].Replace('\\', '/') : null;

    private sealed class Scope : IDisposable { public void Dispose() { } }
}

internal sealed class FakeRegistry : Snow.Core.Platform.IMachineRegistry
{
    public Dictionary<string, Dictionary<string, string>> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Deleted { get; } = new();

    public FakeRegistry With(string key, string name, string value)
    {
        if (!Keys.TryGetValue(key, out var values)) Keys[key] = values = new(StringComparer.OrdinalIgnoreCase);
        values[name] = value;
        return this;
    }

    public IReadOnlyList<string> GetStrings(string key, string name) =>
        Keys.TryGetValue(key, out var v) && v.TryGetValue(name, out var s) ? new[] { s } : Array.Empty<string>();

    public string? QueryLive(string key, string name) => GetStrings(key, name) is [var first, ..] ? first : null;

    public IReadOnlyList<Snow.Core.Platform.RegistryKeyValues> SubKeys(string parentKey) => Keys
        .Where(k => k.Key.StartsWith(parentKey + "\\", StringComparison.OrdinalIgnoreCase) && !k.Key[(parentKey.Length + 1)..].Contains('\\'))
        .Select(k => new Snow.Core.Platform.RegistryKeyValues(k.Key, k.Value)).ToList();

    public IReadOnlyList<Snow.Core.Platform.RegistryKeyValues> KeyTree(string key) => Keys
        .Where(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase) || k.Key.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase))
        .Select(k => new Snow.Core.Platform.RegistryKeyValues(k.Key, k.Value)).ToList();

    public bool SetValue(string key, string name, string value) { With(key, name, value); return true; }

    public bool SetUserValue(string key, string name, string value) => SetValue("HKCU\\" + key, name, value);

    public bool DeleteKey(string key)
    {
        Deleted.Add(key);
        foreach (var k in Keys.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            Keys.Remove(k);
        return true;
    }
}

internal static class TempSettings
{
    public static SettingsStore Create() =>
        new(Path.Combine(Path.GetTempPath(), "snow-tests", Guid.NewGuid().ToString("N"), "settings.json"));
}
