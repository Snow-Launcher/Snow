using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class FriendPlayingWatchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartingStateIsNotNews()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0.AddSeconds(20) };
        Assert.Null(watch.Started("1", "Battlefield 4", T0));
        Assert.Null(watch.Started("1", "Battlefield 4", T0.AddMinutes(1)));
    }

    [Fact]
    public void OnlyStartingFromNoGameIsNews()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0 };
        Assert.Null(watch.Started("1", null, T0.AddSeconds(1)));
        Assert.Equal("Battlefield 4", watch.Started("1", "Battlefield 4", T0.AddSeconds(2)));
        Assert.Null(watch.Started("1", "Battlefield™ 4", T0.AddSeconds(3)));
        Assert.Null(watch.Started("1", "Battlefield 3", T0.AddMinutes(2)));
        Assert.Null(watch.Started("1", null, T0.AddMinutes(3)));
        Assert.Null(watch.Started("1", "Battlefield 4", T0.AddMinutes(4)));
        Assert.Null(watch.Started("1", null, T0.AddHours(4)));
        Assert.Equal("Battlefield 4", watch.Started("1", "Battlefield 4", T0.AddHours(5)));
    }

    [Fact]
    public void GoingBackToTheMenuBetweenMatchesIsNotNews()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0 };
        watch.Started("1", null, T0);
        Assert.Equal("Battlefield 6", watch.Started("1", "Battlefield 6", T0.AddMinutes(1)));
        for (var minute = 10; minute < 120; minute += 10)
        {
            Assert.Null(watch.Started("1", null, T0.AddMinutes(minute)));
            Assert.Null(watch.Started("1", "Battlefield 6", T0.AddMinutes(minute + 5)));
        }
    }

    [Fact]
    public void ALaterSessionIsNewsAgainAfterALongBreak()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0 };
        watch.Started("1", null, T0);
        watch.Started("1", "Battlefield 6", T0.AddMinutes(1));
        watch.Started("1", null, T0.AddMinutes(30));
        Assert.Null(watch.Started("1", "Battlefield 6", T0.AddHours(2)));
        watch.Started("1", null, T0.AddHours(2.5));
        Assert.Equal("Battlefield 6", watch.Started("1", "Battlefield 6", T0.AddHours(4)));
    }

    [Fact]
    public void FirstSightingInAGameIsNotNews()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0 };
        Assert.Null(watch.Started("1", "Battlefield 4", T0.AddMinutes(5)));
    }

    [Fact]
    public void FriendsAreSeparate()
    {
        var watch = new FriendPlayingWatch { QuietUntil = T0 };
        watch.Started("1", null, T0);
        watch.Started("2", null, T0);
        Assert.Equal("Battlefield 4", watch.Started("1", "Battlefield 4", T0.AddSeconds(1)));
        Assert.Equal("Battlefield 4", watch.Started("2", "Battlefield 4", T0.AddSeconds(2)));
    }
}
