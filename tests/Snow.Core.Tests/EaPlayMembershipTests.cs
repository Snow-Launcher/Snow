using System.Text.Json;
using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class EaPlayMembershipTests
{
    [Fact]
    public void The_active_subscription_is_found_among_pending_checkouts()
    {
        using var doc = JsonDocument.Parse("""
            {"me":{"subscriptions":[
              {"level":"STANDARD","status":"PENDING","end":"1970-01-01T00:00:00.000Z","recurring":true},
              {"level":"STANDARD","status":"ACTIVE","end":"2027-01-02T22:11:38.000Z","recurring":true}]}}
            """);

        var play = EaPlayMembership.Read(doc.RootElement, new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.Zero));

        Assert.NotNull(play);
        Assert.Equal("EA Play", play.Name);
        Assert.True(play.Recurring);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 22, 11, 38, TimeSpan.Zero), play.End);
    }

    [Fact]
    public void A_cancelled_subscription_counts_until_it_ends_and_does_not_renew()
    {
        using var doc = JsonDocument.Parse("""{"me":{"subscriptions":[{"level":"STANDARD","status":"ACTIVE_PENDING_EXPIRED","end":"2027-01-02T22:11:38.000Z","recurring":true}]}}""");

        var play = EaPlayMembership.Read(doc.RootElement, new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.Zero));

        Assert.NotNull(play);
        Assert.False(play.Recurring);
        Assert.StartsWith("EA Play · ends ", play.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_ended_or_missing_subscription_is_none()
    {
        using var doc = JsonDocument.Parse("""{"me":{"subscriptions":[{"level":"PRO","status":"ACTIVE","end":"2026-01-01T00:00:00Z","recurring":false}]}}""");

        Assert.Null(EaPlayMembership.Read(doc.RootElement, new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero)));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_known_membership_is_trusted_for_hours_until_it_ends()
    {
        Assert.True(EaPlayMembership.IsFresh(Now.AddHours(-11), Now.AddDays(20), Now));
        Assert.False(EaPlayMembership.IsFresh(Now.AddHours(-13), Now.AddDays(20), Now));
        Assert.False(EaPlayMembership.IsFresh(Now.AddHours(-1), Now.AddMinutes(-1), Now));
    }

    [Fact]
    public void No_membership_is_asked_again_after_minutes_so_a_new_one_counts()
    {
        Assert.True(EaPlayMembership.IsFresh(Now.AddMinutes(-1), null, Now));
        Assert.False(EaPlayMembership.IsFresh(Now.AddMinutes(-10), null, Now));
    }
}
