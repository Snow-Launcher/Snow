using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public sealed class RtpHandshakeTests
{
    [Theory]
    [InlineData(2026, 12, 6, "2785846796")]
    [InlineData(2026, 1, 1, "2788271665")]
    [InlineData(2025, 2, 28, "1665688392")]
    [InlineData(2030, 12, 31, "2464518885")]
    [InlineData(2000, 1, 1, "711076450")]
    public void Launch_codes_follow_the_utc_date(int year, int month, int day, string expected) =>
        Assert.Equal(expected, RtpHandshake.Create(new DateTime(year, month, day, 13, 45, 0, DateTimeKind.Utc)));

    [Fact]
    public void A_local_time_counts_by_its_utc_date()
    {
        var lateEveningWest = new DateTimeOffset(2026, 12, 5, 23, 30, 0, TimeSpan.FromHours(-5));

        Assert.Equal("2785846796", RtpHandshake.Create(lateEveningWest.UtcDateTime));
    }
}
