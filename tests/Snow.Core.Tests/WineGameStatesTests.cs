using Snow.LocalServer.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class WineGameStatesTests
{
    private static readonly DateTime T0 = new(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc);

    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    private static string Step(WineGameSignals signals, double seconds) => WineGameStates.Step(signals, At(seconds));

    [Theory]
    [InlineData("In the menus", GamePresenceKind.Menu)]
    [InlineData("Im Hauptmenü", GamePresenceKind.Menu)]
    [InlineData("En los menús", GamePresenceKind.Menu)]
    [InlineData("В меню", GamePresenceKind.Menu)]
    [InlineData("Multiplayer: Conquest on GUILIN PEAKS as Soldier", GamePresenceKind.InLevel)]
    [InlineData("On Test Range", GamePresenceKind.InLevel)]
    [InlineData("", GamePresenceKind.Unknown)]
    [InlineData("   ", GamePresenceKind.Unknown)]
    [InlineData(null, GamePresenceKind.Unknown)]
    public void ClassifiesTheGamesRichPresence(string? rich, GamePresenceKind kind) =>
        Assert.Equal(kind, WineGameStates.Classify(rich));

    [Fact]
    public void StartingLastsUntilTheGameConnectsToLsx()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true);
        Assert.Equal(WineGameStates.Starting, Step(signals, 1));
        Assert.Equal(WineGameStates.Starting, Step(signals with { SdkConnectedAt = null }, 3));
        Assert.Equal(WineGameStates.NotLoggedIn, Step(signals with { SdkConnectedAt = At(2) }, 2.5));
    }

    [Fact]
    public void LoggingInLastsUntilTheFirstPresence()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, SdkConnectedAt: At(2));
        Assert.Equal(WineGameStates.NotLoggedIn, Step(signals, 8));
        Assert.Equal(WineGameStates.Connecting, Step(signals with { LoggedInAt = At(7) }, 8));
    }

    [Fact]
    public void WithoutLsxTheOldTimersApply()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true);
        Assert.Equal(WineGameStates.Starting, Step(signals, 3));
        Assert.Equal(WineGameStates.NotLoggedIn, Step(signals, 5));
        Assert.Equal(WineGameStates.Connecting, Step(signals, 15));
    }

    [Fact]
    public void BattlelogsServerMeansLoadingAndThePresenceMeansPlaying()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, SdkConnectedAt: At(2), LoggedInAt: At(10), OnServerAt: At(30));
        Assert.Equal(WineGameStates.GameLoading, Step(signals, 31));
        Assert.Equal(WineGameStates.GameLoading, Step(signals, 60));
        Assert.Equal(WineGameStates.Game, Step(signals with { InLevelAt = At(55) }, 60));
    }

    [Fact]
    public void LoadingEndsAfterAMinuteWhenThePresenceNeverSaysSo()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, SdkConnectedAt: At(2), LoggedInAt: At(10), OnServerAt: At(30));
        Assert.Equal(WineGameStates.GameLoading, Step(signals, 89));
        Assert.Equal(WineGameStates.Game, Step(signals, 91));
    }

    [Fact]
    public void AGameThatSendsNoPresenceKeepsTheShortLoadingTimer()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, OnServerAt: At(30));
        Assert.Equal(WineGameStates.GameLoading, Step(signals, 41));
        Assert.Equal(WineGameStates.Game, Step(signals, 43));
    }

    [Fact]
    public void PresenceInALevelBeatsBattlelogsPoll()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, SdkConnectedAt: At(2), LoggedInAt: At(10), InLevelAt: At(40));
        Assert.Equal(WineGameStates.Game, Step(signals, 41));
    }

    [Fact]
    public void BackInTheMenuIsLeavingThenReady()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: true, SdkConnectedAt: At(2), LoggedInAt: At(10), LeftLevelAt: At(100));
        Assert.Equal(WineGameStates.GameLeaving, Step(signals, 101));
        Assert.Equal(WineGameStates.Ready, Step(signals, 104));
    }

    [Fact]
    public void CampaignLoadsAfterLoginAndPlaysOnPresence()
    {
        var signals = new WineGameSignals(At(0), Multiplayer: false, SdkConnectedAt: At(2), LoggedInAt: At(10));
        Assert.Equal(WineGameStates.NotLoggedIn, Step(signals, 9));
        Assert.Equal(WineGameStates.GameLoading, Step(signals, 11));
        Assert.Equal(WineGameStates.Game, Step(signals with { InLevelAt = At(15) }, 16));
        Assert.Equal(WineGameStates.Game, Step(signals, 31));
    }
}
