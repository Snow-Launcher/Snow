using System.Text.Json;
using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class JoinInviteTests
{
    private static JsonElement Reservation(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ReadsTheFriendFromTheReservation() =>
        Assert.Equal(("266073253", "NeYRoZz"), JoinService.InvitePersona(Reservation("""{"joinState":"JOINED_GAME","invitePersona":{"personaId":"266073253","personaName":"NeYRoZz"}}""")));

    [Fact]
    public void ReadsANumericPersonaId() =>
        Assert.Equal(("266073253", "NeYRoZz"), JoinService.InvitePersona(Reservation("""{"invitePersona":{"personaId":266073253,"personaName":"NeYRoZz"}}""")));

    [Theory]
    [InlineData("""{"joinState":"JOINED_GAME"}""")]
    [InlineData("""{"invitePersona":null}""")]
    [InlineData("""{"invitePersona":{"personaId":"266073253"}}""")]
    [InlineData("""{"invitePersona":{"personaId":"abc","personaName":"X"}}""")]
    public void NoFriendWhenTheReservationNamesNone(string json) => Assert.Null(JoinService.InvitePersona(Reservation(json)));
}
